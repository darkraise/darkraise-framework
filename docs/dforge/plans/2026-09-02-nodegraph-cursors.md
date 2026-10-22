# NodeGraph Cursors Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Give `NodeGraph` a cursor per action — a reviewable, consumer-overridable mapping (`Options.Cursors`) that is applied at rest over every affordance and during every gesture, including while the mouse is captured.

**Architecture:** A new `GraphCursorOptions` group (`Options.Cursors`, sibling of `Interaction`/`Nodes`/`Edges`/`Viewport`/`Chrome`) holds one `GraphCursor(CursorType Type, CustomCursor? Custom)` per slot. One resolver on the graph, `ApplyCursor(GraphCursor, GraphNodeHost?)`, replaces `SyncConnectCursor`: it writes `Cursor`/`CustomCursor` on the canvas and on the host under the pointer, then asks the owning window to `RefreshCursor()` — a new internal seam that re-runs the `WM_SETCURSOR` client-area resolution for the captured control and calls `SetCursor`, because Windows sends no `WM_SETCURSOR` while the mouse is captured and every graph gesture captures. The hover resolution is factored into a pure `ResolveHoverCursor` that also sees the press-only grips (reconnect, waypoint, resize, annotation), in the order `PressCanvas` tests them; every gesture `Begin*` applies its cursor after `CaptureMouse()`, and every teardown calls `RestoreCursor()` (the hover resolution at the pointer's last position) *before* `ReleaseMouseCapture()` so the refresh still fires. `Control.HandleSetCursor` (the per-HWND path) delegates to the window's `ResolveCursorTarget` so directional, `No`, `None` and custom cursors work for HWND-hosted controls too.

**Tech Stack:** .NET 10 (`net10.0-windows`), C# with nullable and file-scoped namespaces, Darkraise.Win32UI (retained-mode controls over one HWND, `InputRouter` capture, user32 `SetCursor`/`LoadCursorW` via `NativeMethods`), xUnit tests in `tests/Darkraise.Tests`, csharpier 1.2.6 (global tool).

**Spec:** `D:\Repositories\Personal\darkraise-framework\docs\superpowers\specs\2026-09-02-win32ui-nodegraph-cursors-design.md` — the whole spec (sub-project D of the 2026-09-02 review). Errata against the spec found while planning are listed under "Deviations from the spec" at the end; each is also named in the task that implements it.

## Global Constraints

- Branch: `feat/nodegraph-cursors` off local `master` in `D:\Repositories\Personal\darkraise-framework`. Do not merge or push.
- `GraphCursor` is `public readonly record struct GraphCursor(CursorType Type, CustomCursor? Custom = null)` in namespace `Darkraise.Win32UI.Controls`, file `Controls/NodeGraph/Options/GraphCursorOptions.cs`.
- `GraphCursorOptions : GraphOptionsGroup` is `public sealed`, exposed as `GraphOptions.Cursors` (get-only, `= new()`), subscribed in `GraphOptions.Subscribe` like the other five groups. Every slot is a property with a backing field and `Set(ref _field, value)` change notification. Presets (`N8n`, `DrawIo`, `Uml`, `RScript`) write no cursor slot.
- Slot defaults (the spec table's "Default" column, stock `CursorType` values, `Custom = null`):

  | Slot | Default | Spec rows |
  |---|---|---|
  | `Idle` | `Arrow` | 1, 36 (at rest) |
  | `NodeHover` | `Arrow` | 2 |
  | `NodeDrag` | `SizeAll` | 19, 20 |
  | `Pan` | `SizeAll` | 21, 36 (while panning) |
  | `Marquee` | `Cross` | 22 |
  | `Port` | `Hand` | 3, 4, 5, 6, 23 |
  | `Edge` | `Hand` | 7 |
  | `ConnectFree` | `Cross` | 24, 27 |
  | `ConnectValid` | `Hand` | 25, 27 |
  | `ConnectInvalid` | `No` | 26, 27 |
  | `Reconnect` | `SizeAll` | 8 |
  | `Waypoint` | `SizeAll` | 9, 28 |
  | `WaypointInsert` | `Cross` | 10 |
  | `ResizeNS` | `SizeNS` | 11, 29 |
  | `ResizeNWSE` | `SizeNWSE` | 12, 29 |
  | `ResizeNESW` | `SizeNESW` | 13, 29 |
  | `Annotation` | `SizeAll` | 14 |
  | `AnnotationDrag` | `SizeAll` | 30 |
  | `AnnotationResizeNWSE` | `SizeNWSE` | 15, 31 |
  | `AnnotationResizeNESW` | `SizeNESW` | 15, 31 |
  | `Draw` | `Cross` | 32, 33 |
  | `Minimap` | `Hand` | 17 |

  Rows 16 (overlay buttons, `Button` sets `Cursor = Hand` itself), 18 (press pending: unchanged until promotion), 34 (auto-pan: the gesture's cursor stays applied under capture) and 35 (label editor: `TextBox` owns `IBeam`) need no slot. The spec's `EdgeDrag` and `LabelEdit` slots are **not** created: no mapping row consumes `EdgeDrag`, and `TextBox` rewrites its own `Cursor = IBeam` on two internal paths (`TextBox.cs:1109`, `:1233`) so a `LabelEdit` slot could not be honoured reliably.
- Grip-to-cursor rules: `GraphResizeHandle.Top`/`Bottom` → `ResizeNS`; `TopLeft`/`BottomRight` → `ResizeNWSE`; `TopRight`/`BottomLeft` → `ResizeNESW`. `GraphAnnotationHandle.TopLeft`/`BottomRight` → `AnnotationResizeNWSE`; `TopRight`/`BottomLeft` → `AnnotationResizeNESW`. Waypoint grip: `IsMidpoint` → `WaypointInsert` at rest, `Waypoint` while dragging (row 28 gives a midpoint insert the same drag cursor as a filled grip).
- Hover resolution order (rows 1-17, 32, 36 at rest), each returning the first match: overlay child → `Idle`; `!Options.Interaction.Interactive` → `Idle`; draw armed → `Draw`; `ReconnectTargetAt` → `Reconnect`; `WaypointGripAt` → `WaypointInsert`/`Waypoint`; handle (port, centre disc grip through `HandleAt`, perimeter compass grip) → `Port`; `ResizeHandleAt` → by grip; edge → `Edge`; connect affordance (centre disc, perimeter band) → `Port`; node → `NodeHover`; `AnnotationHandleAt` → by corner; `AnnotationAt` → `Annotation`; else `Idle`. This is `PressCanvas`'s order; `PressHost` tests the waypoint grip after the resize grip, and where the two disagree the canvas order wins (see Deviations).
- `ApplyCursor` is called **after** `CaptureMouse()` in every `Begin*`, and `RestoreCursor()` is called **before** `ReleaseMouseCapture()` in every teardown, because `Window.RefreshCursor()` is a no-op without capture.
- `Window.RefreshCursor()` is `internal`, reads `InputRouter.CapturedControl`, resolves through the existing `ResolveCursorTarget(HTCLIENT, …)`, and loads `IDC_ARROW` explicitly when the resolution defers (under capture there is no `DefWindowProc` to defer to). `SetCursor` goes through one private `SetCursorHandle(IntPtr)` that a test can redirect with `Window.SetCursorForTest`.
- Analyzer DRUI020 (hardcoded theme literal) is an **error** in `Controls/**`: numeric literals in flagged positions fail the build. Nothing in this plan introduces a numeric literal in NodeGraph code; if one is needed, give it a `[ThemeExempt("...")]` constant like the neighbouring code.
- Repo rules: file-scoped namespaces, nullable enabled, comments only where the WHY is non-obvious (the WM_SETCURSOR-under-capture reason is one such WHY and gets a one-line comment), English only, commit subjects `<type>(<scope>): <subject>` ≤ 50 chars imperative with **no trailer lines of any kind**, format with the global `csharpier format .` (never `dotnet csharpier`), and run `dotnet build-server shutdown` after every build or test invocation.

---

## Test harness

Run from `D:\Repositories\Personal\darkraise-framework`. The test project builds `Darkraise.Win32UI` itself, so no separate solution build is needed per task; build the solution once at the end.

```powershell
# One test class (fast, ~1-2 min including the incremental build). Always follow with the shutdown.
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCursorTests"; dotnet build-server shutdown

# Several classes at once
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCursorTests|FullyQualifiedName~NodeGraphConnectAffordancePaintTests"; dotnet build-server shutdown

# Full solution build + full suite (end of plan)
dotnet build "Darkraise Framework.slnx"; dotnet build-server shutdown
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj; dotnet build-server shutdown

# Format before every commit
csharpier format .
```

Give each `dotnet test` invocation a 10-minute timeout in the tool call. The `ThemeManager` xUnit collection serialises the Win32UI tests; every test class that constructs a `Control`, `Window` or `NodeGraph` must carry `[Collection("ThemeManager")]` and call `ThemeManager.Initialize()` in its constructor. `CursorMappingTests` and `WindowCursorTests` today test only pure statics and have neither; this plan adds both to them because they gain tests that construct controls.

Conventions the tests rely on (all verified 2026-09-02):

- `InternalsVisibleTo("Darkraise.Tests")` is set, so `internal` members and `protected internal` overrides (`graph.OnMouseUp`, `graph.OnMouseLeave`, `graph.UpdateHover`) are callable from tests.
- Headless graph: `new NodeGraph { Width = 800, Height = 600, IsVisualNode = true }` then `graph.ArrangeOverride(new Rectangle(0, 0, 800, 600))`. Zoom 1 and no pan, so screen and graph coordinates coincide. `graph.SetDragThresholdForTests(4, 4)` makes the click tolerance deterministic.
- Gesture seams: `OnMouseDownForTests(button, x, y, shift, control, space)`, `OnMouseMoveForTests(x, y)` / `OnMouseMove(x, y)`, `OnMouseUpForTests(button, x, y)` / `OnMouseUp(button, x, y)`, `OnHostPressedForTests(host, button, hostX, hostY)`, `BeginNodeDragForTests(node, x, y)`, `BeginConnectionForTests(node, handle, x, y)`, `UpdateConnectionForTests(x, y)`, `CancelConnectionForTests()`, `HandleKeyForTests(0x1B, shift: false)` (Escape), `CurrentModeForTests`, `MinimapForTests`.
- Shared fixtures already in the test project: `NodeGraphEdgeStyleTests.TwoNodes()` (`a` (0,0) 100x50, `b` (300,200) 100x50, straight edge `e` from a's out port (100,25) to b's in port (300,225)); `NodeGraphCenterConnectTests.TwoCards(mode)` (`a` (100,100) 100x50, `b` (400,100) 100x50, threshold 2) with `HostOf(graph, id)` and `PressAt(graph, id, graphX, graphY)`; `NodeGraphAnnotationGestureTests.Selected()` (one selected annotation (100,100) 300x200, threshold 4); `NodeGraphDragModeTests.Canvas()` (`a` (100,100) 80x40, threshold 4); `NodeGraphAnnotationTests.EmptyGraph()`.
- Node geometry helpers: `graph.HandlePosition(node, handle)` (port centre), `NodeGraph.ResizeHandlePosition(node, GraphResizeHandle)`, `NodeGraph.AnnotationHandlePosition(annotation, GraphAnnotationHandle)`. Default node type carries handles `in` (Left, `HandleKind.Target`) and `out` (Right, `HandleKind.Source`) at mid-height. `HandleHitRadius` = 6, `ResizeHandleHitRadius` = 6, waypoint grip hit radius = 7 px, connection snap radius = 20, annotation border band = 8 px, edge pick tolerance = 6 px.
- Headless window with a router: `var window = new Window { Width = 800, Height = 600 }; var router = new InputRouter(window); window.SetInputRouterForTest(router); window.Add(control);` then `control.CaptureMouse()` routes to `router.Capture(control)` (`ControlCaptureTests` does exactly this; `SetCapture(IntPtr.Zero)` is harmless).
- A real `CustomCursor` for tests: `CustomCursor.FromBgra(bgra, 16, 16, 0, 0)` with a 16x16x4 opaque buffer (`CustomCursorTests.SolidBgra`).
- `NativeMethods.LoadCursorW(IntPtr.Zero, (IntPtr)NativeConstants.IDC_*)` returns the same shared handle for the same id every time, so a test can compare handles.

---

### Task 1: `GraphCursor` and `GraphCursorOptions` as `Options.Cursors`

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphCursorOptions.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphOptions.cs:23-31` (add the `Cursors` property) and `:57-64` (`Subscribe`)
- Test: `tests/Darkraise.Tests/Win32UI/GraphOptionsTests.cs`

**Interfaces:**
- Consumes: `GraphOptionsGroup.Set<T>(ref T field, T value)`; `CursorType`; `CustomCursor`.
- Produces: `public readonly record struct GraphCursor(CursorType Type, CustomCursor? Custom = null)`; `public sealed class GraphCursorOptions : GraphOptionsGroup` with the 22 `GraphCursor` properties of the Global Constraints table; `public GraphCursorOptions GraphOptions.Cursors { get; }`. Every later task reads `Options.Cursors.<Slot>`.

- [ ] **Step 1: Write the failing tests**

Append inside the `GraphOptionsTests` class in `tests/Darkraise.Tests/Win32UI/GraphOptionsTests.cs` (before its closing brace):

```csharp
    [Fact]
    public void CursorDefaultsFollowTheMappingTable()
    {
        var cursors = new GraphOptions().Cursors;

        Assert.Equal(new GraphCursor(CursorType.Arrow), cursors.Idle);
        Assert.Equal(new GraphCursor(CursorType.Arrow), cursors.NodeHover);
        Assert.Equal(new GraphCursor(CursorType.SizeAll), cursors.NodeDrag);
        Assert.Equal(new GraphCursor(CursorType.SizeAll), cursors.Pan);
        Assert.Equal(new GraphCursor(CursorType.Cross), cursors.Marquee);
        Assert.Equal(new GraphCursor(CursorType.Hand), cursors.Port);
        Assert.Equal(new GraphCursor(CursorType.Hand), cursors.Edge);
        Assert.Equal(new GraphCursor(CursorType.Cross), cursors.ConnectFree);
        Assert.Equal(new GraphCursor(CursorType.Hand), cursors.ConnectValid);
        Assert.Equal(new GraphCursor(CursorType.No), cursors.ConnectInvalid);
        Assert.Equal(new GraphCursor(CursorType.SizeAll), cursors.Reconnect);
        Assert.Equal(new GraphCursor(CursorType.SizeAll), cursors.Waypoint);
        Assert.Equal(new GraphCursor(CursorType.Cross), cursors.WaypointInsert);
        Assert.Equal(new GraphCursor(CursorType.SizeNS), cursors.ResizeNS);
        Assert.Equal(new GraphCursor(CursorType.SizeNWSE), cursors.ResizeNWSE);
        Assert.Equal(new GraphCursor(CursorType.SizeNESW), cursors.ResizeNESW);
        Assert.Equal(new GraphCursor(CursorType.SizeAll), cursors.Annotation);
        Assert.Equal(new GraphCursor(CursorType.SizeAll), cursors.AnnotationDrag);
        Assert.Equal(new GraphCursor(CursorType.SizeNWSE), cursors.AnnotationResizeNWSE);
        Assert.Equal(new GraphCursor(CursorType.SizeNESW), cursors.AnnotationResizeNESW);
        Assert.Equal(new GraphCursor(CursorType.Cross), cursors.Draw);
        Assert.Equal(new GraphCursor(CursorType.Hand), cursors.Minimap);
    }

    [Fact]
    public void SettingACursorSlotRaisesChangedWithItsNameOnce()
    {
        var options = new GraphOptions();
        var seen = new List<string>();
        options.Cursors.Changed = seen.Add;

        options.Cursors.Pan = new GraphCursor(CursorType.Hand);
        options.Cursors.Pan = new GraphCursor(CursorType.Hand);

        Assert.Equal(["Pan"], seen);
    }

    /// <summary>
    /// A GraphCursor is a value: the same type and the same custom instance compare equal, so a
    /// no-op rewrite raises nothing, while a different custom instance is a change.
    /// </summary>
    [Fact]
    public void ACursorSlotComparesTypeAndCustomInstance()
    {
        Assert.Equal(new GraphCursor(CursorType.Hand), new GraphCursor(CursorType.Hand, null));
        Assert.NotEqual(new GraphCursor(CursorType.Hand), new GraphCursor(CursorType.Arrow));
    }

    [Fact]
    public void PresetsLeaveEveryCursorSlotAtItsDefault()
    {
        var defaults = new GraphOptions().Cursors;

        foreach (var preset in new[] { GraphOptions.N8n(), GraphOptions.DrawIo(), GraphOptions.Uml(), GraphOptions.RScript() })
        foreach (var slot in typeof(GraphCursorOptions).GetProperties())
            Assert.Equal(slot.GetValue(defaults), slot.GetValue(preset.Cursors));
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~GraphOptionsTests"; dotnet build-server shutdown`
Expected: build FAILS with `CS1061: 'GraphOptions' does not contain a definition for 'Cursors'` and `CS0246: The type or namespace name 'GraphCursor' could not be found`.

- [ ] **Step 3: Create the group**

Create `src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphCursorOptions.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>
/// One cursor for one canvas state: a stock <see cref="CursorType"/>, and an optional
/// <see cref="CustomCursor"/> that wins over it when set. The graph writes both to
/// <see cref="Control.Cursor"/> and <see cref="Control.CustomCursor"/> of whichever control the
/// pointer is over.
/// </summary>
public readonly record struct GraphCursor(CursorType Type, CustomCursor? Custom = null);

/// <summary>
/// The cursor for each thing the pointer can rest on or be doing on the canvas. Stock Win32 cursors
/// by default, and no preset writes a slot. The overlay's buttons and the inline label editor are
/// hit-test targets of their own and keep the cursors their controls set (a hand, an I-beam), so
/// they have no slot here.
/// </summary>
public sealed class GraphCursorOptions : GraphOptionsGroup
{
    private GraphCursor _idle = new(CursorType.Arrow);
    private GraphCursor _nodeHover = new(CursorType.Arrow);
    private GraphCursor _nodeDrag = new(CursorType.SizeAll);
    private GraphCursor _pan = new(CursorType.SizeAll);
    private GraphCursor _marquee = new(CursorType.Cross);
    private GraphCursor _port = new(CursorType.Hand);
    private GraphCursor _edge = new(CursorType.Hand);
    private GraphCursor _connectFree = new(CursorType.Cross);
    private GraphCursor _connectValid = new(CursorType.Hand);
    private GraphCursor _connectInvalid = new(CursorType.No);
    private GraphCursor _reconnect = new(CursorType.SizeAll);
    private GraphCursor _waypoint = new(CursorType.SizeAll);
    private GraphCursor _waypointInsert = new(CursorType.Cross);
    private GraphCursor _resizeNS = new(CursorType.SizeNS);
    private GraphCursor _resizeNWSE = new(CursorType.SizeNWSE);
    private GraphCursor _resizeNESW = new(CursorType.SizeNESW);
    private GraphCursor _annotation = new(CursorType.SizeAll);
    private GraphCursor _annotationDrag = new(CursorType.SizeAll);
    private GraphCursor _annotationResizeNWSE = new(CursorType.SizeNWSE);
    private GraphCursor _annotationResizeNESW = new(CursorType.SizeNESW);
    private GraphCursor _draw = new(CursorType.Cross);
    private GraphCursor _minimap = new(CursorType.Hand);

    /// <summary>Blank canvas at rest, in both drag modes: there is no stock open-hand cursor.</summary>
    public GraphCursor Idle
    {
        get => _idle;
        set => Set(ref _idle, value);
    }

    /// <summary>Over a node's body.</summary>
    public GraphCursor NodeHover
    {
        get => _nodeHover;
        set => Set(ref _nodeHover, value);
    }

    /// <summary>While nodes are being dragged, over an attach candidate or not.</summary>
    public GraphCursor NodeDrag
    {
        get => _nodeDrag;
        set => Set(ref _nodeDrag, value);
    }

    /// <summary>While panning, whichever button or mode started the pan, on a locked graph too.</summary>
    public GraphCursor Pan
    {
        get => _pan;
        set => Set(ref _pan, value);
    }

    /// <summary>While a marquee is armed or being swept.</summary>
    public GraphCursor Marquee
    {
        get => _marquee;
        set => Set(ref _marquee, value);
    }

    /// <summary>Over anything a press would start a connection from: a port, the centre disc, the perimeter band or compass grip.</summary>
    public GraphCursor Port
    {
        get => _port;
        set => Set(ref _port, value);
    }

    /// <summary>Over an edge's stroke.</summary>
    public GraphCursor Edge
    {
        get => _edge;
        set => Set(ref _edge, value);
    }

    /// <summary>Connecting or reconnecting with the free end over nothing.</summary>
    public GraphCursor ConnectFree
    {
        get => _connectFree;
        set => Set(ref _connectFree, value);
    }

    /// <summary>Connecting or reconnecting with the free end snapped to a target the drop would accept.</summary>
    public GraphCursor ConnectValid
    {
        get => _connectValid;
        set => Set(ref _connectValid, value);
    }

    /// <summary>Connecting or reconnecting with the free end snapped to a target <see cref="GraphInteractionOptions.IsValidConnection"/> rejects.</summary>
    public GraphCursor ConnectInvalid
    {
        get => _connectInvalid;
        set => Set(ref _connectInvalid, value);
    }

    /// <summary>Over the endpoint grip of a selected, reconnectable edge.</summary>
    public GraphCursor Reconnect
    {
        get => _reconnect;
        set => Set(ref _reconnect, value);
    }

    /// <summary>Over a filled waypoint grip, and while any waypoint is being dragged (a midpoint insert included).</summary>
    public GraphCursor Waypoint
    {
        get => _waypoint;
        set => Set(ref _waypoint, value);
    }

    /// <summary>Over a hollow midpoint grip, which a drag turns into a new waypoint.</summary>
    public GraphCursor WaypointInsert
    {
        get => _waypointInsert;
        set => Set(ref _waypointInsert, value);
    }

    /// <summary>The Top and Bottom resize grips, at rest and while resizing.</summary>
    public GraphCursor ResizeNS
    {
        get => _resizeNS;
        set => Set(ref _resizeNS, value);
    }

    /// <summary>The TopLeft and BottomRight resize grips, at rest and while resizing.</summary>
    public GraphCursor ResizeNWSE
    {
        get => _resizeNWSE;
        set => Set(ref _resizeNWSE, value);
    }

    /// <summary>The TopRight and BottomLeft resize grips, at rest and while resizing.</summary>
    public GraphCursor ResizeNESW
    {
        get => _resizeNESW;
        set => Set(ref _resizeNESW, value);
    }

    /// <summary>Over an annotation's border band or caption band, where a press selects and arms a move.</summary>
    public GraphCursor Annotation
    {
        get => _annotation;
        set => Set(ref _annotation, value);
    }

    /// <summary>While an annotation is being dragged.</summary>
    public GraphCursor AnnotationDrag
    {
        get => _annotationDrag;
        set => Set(ref _annotationDrag, value);
    }

    /// <summary>The TopLeft and BottomRight annotation corners, at rest and while resizing.</summary>
    public GraphCursor AnnotationResizeNWSE
    {
        get => _annotationResizeNWSE;
        set => Set(ref _annotationResizeNWSE, value);
    }

    /// <summary>The TopRight and BottomLeft annotation corners, at rest and while resizing.</summary>
    public GraphCursor AnnotationResizeNESW
    {
        get => _annotationResizeNESW;
        set => Set(ref _annotationResizeNESW, value);
    }

    /// <summary>While a draw-annotation is armed and while the rectangle is being swept.</summary>
    public GraphCursor Draw
    {
        get => _draw;
        set => Set(ref _draw, value);
    }

    /// <summary>Over the minimap panel.</summary>
    public GraphCursor Minimap
    {
        get => _minimap;
        set => Set(ref _minimap, value);
    }
}
```

In `src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphOptions.cs`, after `public GraphChromeOptions Chrome { get; } = new();` add:

```csharp
    public GraphCursorOptions Cursors { get; } = new();
```

and in `Subscribe`, after `Chrome.Changed = changed;` add:

```csharp
        Cursors.Changed = changed;
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~GraphOptionsTests|FullyQualifiedName~GraphOptionsWiringTests"; dotnet build-server shutdown`
Expected: PASS.

- [ ] **Step 5: Format and commit**

```powershell
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphCursorOptions.cs src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphOptions.cs tests/Darkraise.Tests/Win32UI/GraphOptionsTests.cs
git commit -m "feat(nodegraph): add GraphCursorOptions"
```

---

### Task 2: `Window.RefreshCursor()` — apply a cursor while the mouse is captured

**Files:**
- Modify: `src/Darkraise.Win32UI/Core/InputRouter.cs:109` (add `CapturedControl` next to `IsCapturedBy`)
- Modify: `src/Darkraise.Win32UI/Controls/Window.cs:1269-1292` (`WM_SETCURSOR` block routes through `SetCursorHandle`), `:1684` (add `RefreshCursor`, `StockCursorHandle`, `SetCursorHandle` after `MapCursorId`), `:1882` (add `SetCursorForTest` next to `SetInputRouterForTest`)
- Test: `tests/Darkraise.Tests/Win32UI/WindowCursorTests.cs`

**Interfaces:**
- Consumes: `Window.ResolveCursorTarget(int hitTestCode, bool hasTitleBar, CursorType hoveredCursor, IntPtr? hoveredCustomHandle)` → `CursorTarget(IntPtr? CustomHandle, int? StockId)`; `InputRouter._capturedControl`; `NativeMethods.SetCursor`, `NativeMethods.LoadCursorW`.
- Produces: `internal Control? InputRouter.CapturedControl { get; }`; `internal void Window.RefreshCursor()`; `internal static IntPtr Window.StockCursorHandle(int stockId)`; `internal Action<IntPtr>? Window.SetCursorForTest { get; set; }`. Task 3 uses `StockCursorHandle`; Task 4's `ApplyCursor` calls `RefreshCursor()`.

- [ ] **Step 1: Write the failing tests**

Replace the head of `tests/Darkraise.Tests/Win32UI/WindowCursorTests.cs` (the `using` lines through the class declaration) with:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class WindowCursorTests
{
    public WindowCursorTests() => ThemeManager.Initialize();

    private sealed class Probe : Control { }

    /// <summary>A bare window with a router and one child, with SetCursor redirected into a list.</summary>
    private static (Window Window, Probe Probe, List<IntPtr> Applied) CapturableProbe(CursorType cursor)
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var probe = new Probe { Cursor = cursor };
        window.Add(probe);
        var applied = new List<IntPtr>();
        window.SetCursorForTest = applied.Add;
        return (window, probe, applied);
    }

    private static byte[] SolidBgra(int w, int h)
    {
        var buf = new byte[w * h * 4];
        for (int i = 0; i < buf.Length; i += 4)
        {
            buf[i + 2] = 0xFF;
            buf[i + 3] = 0xFF;
        }
        return buf;
    }

    /// <summary>
    /// Windows sends no WM_SETCURSOR while the mouse is captured, so a cursor written mid-gesture
    /// has to be pushed through SetCursor by hand — this is that push.
    /// </summary>
    [Fact]
    public void RefreshCursor_AppliesTheCapturedControlsCursor()
    {
        var (window, probe, applied) = CapturableProbe(CursorType.SizeAll);

        probe.CaptureMouse();
        window.RefreshCursor();

        Assert.Equal([Window.StockCursorHandle(NativeConstants.IDC_SIZEALL)], applied);
    }

    /// <summary>
    /// The WM_SETCURSOR path defers Arrow to DefWindowProc. Under capture nothing runs after the
    /// refresh, so deferring would leave the previous gesture cursor on screen: Arrow is loaded.
    /// </summary>
    [Fact]
    public void RefreshCursor_LoadsTheArrowRatherThanDeferring()
    {
        var (window, probe, applied) = CapturableProbe(CursorType.Arrow);

        probe.CaptureMouse();
        window.RefreshCursor();

        Assert.Equal([Window.StockCursorHandle(NativeConstants.IDC_ARROW)], applied);
    }

    [Fact]
    public void RefreshCursor_SuppressesTheCursorForNone()
    {
        var (window, probe, applied) = CapturableProbe(CursorType.None);

        probe.CaptureMouse();
        window.RefreshCursor();

        Assert.Equal([IntPtr.Zero], applied);
    }

    [Fact]
    public void RefreshCursor_PrefersACustomCursor()
    {
        var (window, probe, applied) = CapturableProbe(CursorType.SizeAll);
        using var custom = CustomCursor.FromBgra(SolidBgra(16, 16), 16, 16, 0, 0);
        probe.CustomCursor = custom;

        probe.CaptureMouse();
        window.RefreshCursor();

        Assert.Equal([custom.Handle], applied);
    }

    [Fact]
    public void RefreshCursor_IsANoOpWithoutCapture()
    {
        var (window, _, applied) = CapturableProbe(CursorType.SizeAll);

        window.RefreshCursor();

        Assert.Empty(applied);
    }

    [Fact]
    public void RefreshCursor_IsANoOpOnceCaptureIsReleased()
    {
        var (window, probe, applied) = CapturableProbe(CursorType.SizeAll);
        probe.CaptureMouse();
        probe.ReleaseMouseCapture();

        window.RefreshCursor();

        Assert.Empty(applied);
    }

    [Fact]
    public void RefreshCursor_IsANoOpOnAWindowWithoutARouter()
    {
        var window = new Window { Width = 800, Height = 600 };
        var applied = new List<IntPtr>();
        window.SetCursorForTest = applied.Add;

        window.RefreshCursor();

        Assert.Empty(applied);
    }
```

Leave the five existing `ResolveSetCursorId` tests in the class exactly as they are (they follow the new members).

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~WindowCursorTests"; dotnet build-server shutdown`
Expected: build FAILS with `CS1061: 'Window' does not contain a definition for 'SetCursorForTest'` / `'RefreshCursor'` / `'StockCursorHandle'`.

- [ ] **Step 3: Expose the captured control on the router**

In `src/Darkraise.Win32UI/Core/InputRouter.cs`, directly after `internal bool IsCapturedBy(Control control) => _capturedControl == control;` add:

```csharp
    /// <summary>The control holding the mouse capture, or null.</summary>
    internal Control? CapturedControl => _capturedControl;
```

- [ ] **Step 4: Add the refresh and the seam on the window**

In `src/Darkraise.Win32UI/Controls/Window.cs`, inside the `WM_SETCURSOR` block (the `if (msg == NativeConstants.WM_SETCURSOR && _inputRouter is not null)` body), replace the two branches that call `NativeMethods.SetCursor` with:

```csharp
            if (resolution.CustomHandle is { } customHandle)
            {
                SetCursorHandle(customHandle);
                return (IntPtr)1;
            }
            if (resolution.StockId is { } id)
            {
                SetCursorHandle(StockCursorHandle(id));
                return (IntPtr)1;
            }
```

Directly after the `MapCursorId` method add:

```csharp
    /// <summary>
    /// Re-run the client-area cursor resolution for the control holding the mouse capture and apply
    /// it now. Windows sends WM_SETCURSOR only for mouse messages delivered without capture, so a
    /// cursor a control writes mid-gesture would otherwise wait for the release. A no-op without
    /// capture: the next mouse message applies the property through the normal path, and outside a
    /// gesture the pointer may be over a border or another window where our cursor does not belong.
    /// </summary>
    internal void RefreshCursor()
    {
        if (_inputRouter?.CapturedControl is not { } captured)
            return;

        var resolution = ResolveCursorTarget(
            NativeConstants.HTCLIENT,
            _titleBar is not null,
            captured.Cursor,
            captured.CustomCursor?.Handle
        );

        // Arrow resolves to "defer to the OS"; under capture nothing runs after this, so load it.
        SetCursorHandle(resolution.CustomHandle ?? StockCursorHandle(resolution.StockId ?? NativeConstants.IDC_ARROW));
    }

    /// <summary>The shared HCURSOR for an <c>IDC_*</c> id. <c>0</c> is the <see cref="CursorType.None"/> suppress sentinel and yields a null cursor.</summary>
    internal static IntPtr StockCursorHandle(int stockId) =>
        stockId == 0 ? IntPtr.Zero : NativeMethods.LoadCursorW(IntPtr.Zero, (IntPtr)stockId);

    private void SetCursorHandle(IntPtr handle)
    {
        if (SetCursorForTest is { } record)
            record(handle);
        else
            NativeMethods.SetCursor(handle);
    }
```

Directly after `internal void SetInputRouterForTest(InputRouter router) => _inputRouter = router;` add:

```csharp
    /// <summary>Test seam — receives the HCURSOR a cursor apply would hand to <c>SetCursor</c>, on a Window with no HWND.</summary>
    internal Action<IntPtr>? SetCursorForTest { get; set; }
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~WindowCursorTests|FullyQualifiedName~CursorMappingTests|FullyQualifiedName~ControlCaptureTests"; dotnet build-server shutdown`
Expected: PASS.

- [ ] **Step 6: Format and commit**

```powershell
csharpier format .
git add src/Darkraise.Win32UI/Core/InputRouter.cs src/Darkraise.Win32UI/Controls/Window.cs tests/Darkraise.Tests/Win32UI/WindowCursorTests.cs
git commit -m "feat(win32ui): add Window.RefreshCursor"
```

---

### Task 3: Unify `Control.HandleSetCursor` with the window's resolver

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Control.cs:1190-1210` (`HandleSetCursor`)
- Test: `tests/Darkraise.Tests/Win32UI/CursorMappingTests.cs`

**Interfaces:**
- Consumes: `Window.ResolveCursorTarget(...)`, `Window.StockCursorHandle(int)` (Task 2), `Control.Cursor`, `Control.CustomCursor`.
- Produces: `internal IntPtr Control.ResolveClientCursorHandle()` — the HCURSOR the per-HWND `WM_SETCURSOR` path applies over the client area; `HandleSetCursor` calls it.

- [ ] **Step 1: Write the failing tests**

Replace the whole of `tests/Darkraise.Tests/Win32UI/CursorMappingTests.cs` with:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class CursorMappingTests
{
    public CursorMappingTests() => ThemeManager.Initialize();

    private sealed class Probe : Control { }

    private static byte[] SolidBgra(int w, int h)
    {
        var buf = new byte[w * h * 4];
        for (int i = 0; i < buf.Length; i += 4)
        {
            buf[i + 2] = 0xFF;
            buf[i + 3] = 0xFF;
        }
        return buf;
    }

    [Theory]
    [InlineData(CursorType.SizeNWSE, NativeConstants.IDC_SIZENWSE)]
    [InlineData(CursorType.SizeNESW, NativeConstants.IDC_SIZENESW)]
    [InlineData(CursorType.No, NativeConstants.IDC_NO)]
    public void ResolveSetCursorId_MapsNewStockCursors(CursorType hovered, int expectedIdc)
    {
        int? id = Window.ResolveSetCursorId(NativeConstants.HTCLIENT, hasTitleBar: false, hovered);
        Assert.Equal(expectedIdc, id);
    }

    [Fact]
    public void ResolveSetCursorId_NoneReturnsSuppressSentinel()
    {
        int? id = Window.ResolveSetCursorId(NativeConstants.HTCLIENT, hasTitleBar: false, CursorType.None);
        Assert.Equal(0, id); // 0 == suppress system cursor (SetCursor NULL)
    }

    /// <summary>
    /// The per-HWND path used to map six cursors and fall back to Arrow for the rest, so a
    /// SizeNWSE grip in an HWND-hosted control showed an arrow. It now shares the window's mapping.
    /// </summary>
    [Theory]
    [InlineData(CursorType.Arrow, NativeConstants.IDC_ARROW)]
    [InlineData(CursorType.Hand, NativeConstants.IDC_HAND)]
    [InlineData(CursorType.IBeam, NativeConstants.IDC_IBEAM)]
    [InlineData(CursorType.Cross, NativeConstants.IDC_CROSS)]
    [InlineData(CursorType.SizeWE, NativeConstants.IDC_SIZEWE)]
    [InlineData(CursorType.SizeNS, NativeConstants.IDC_SIZENS)]
    [InlineData(CursorType.SizeAll, NativeConstants.IDC_SIZEALL)]
    [InlineData(CursorType.Wait, NativeConstants.IDC_WAIT)]
    [InlineData(CursorType.SizeNWSE, NativeConstants.IDC_SIZENWSE)]
    [InlineData(CursorType.SizeNESW, NativeConstants.IDC_SIZENESW)]
    [InlineData(CursorType.No, NativeConstants.IDC_NO)]
    public void HwndControls_ResolveEveryStockCursor(CursorType cursor, int expectedIdc)
    {
        var control = new Probe { Cursor = cursor };

        Assert.Equal(Window.StockCursorHandle(expectedIdc), control.ResolveClientCursorHandle());
    }

    [Fact]
    public void HwndControls_SuppressTheCursorForNone()
    {
        Assert.Equal(IntPtr.Zero, new Probe { Cursor = CursorType.None }.ResolveClientCursorHandle());
    }

    [Fact]
    public void HwndControls_HonourACustomCursorOverTheStockOne()
    {
        using var custom = CustomCursor.FromBgra(SolidBgra(16, 16), 16, 16, 0, 0);
        var control = new Probe { Cursor = CursorType.Hand, CustomCursor = custom };

        Assert.Equal(custom.Handle, control.ResolveClientCursorHandle());
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~CursorMappingTests"; dotnet build-server shutdown`
Expected: build FAILS with `CS1061: 'CursorMappingTests.Probe' does not contain a definition for 'ResolveClientCursorHandle'`.

- [ ] **Step 3: Route the per-HWND path through the shared resolver**

In `src/Darkraise.Win32UI/Controls/Control.cs`, replace the whole `HandleSetCursor` method with:

```csharp
    private IntPtr HandleSetCursor(IntPtr lParam)
    {
        // Only override cursor in client area (HTCLIENT = 1).
        // Let Windows handle non-client areas (borders, title bar) for resize cursors.
        int hitTest = (short)(lParam.ToInt64() & 0xFFFF);
        if (hitTest != NativeConstants.HTCLIENT)
            return NativeMethods.DefWindowProcW(Handle, NativeConstants.WM_SETCURSOR, Handle, lParam);

        NativeMethods.SetCursor(ResolveClientCursorHandle());
        return (IntPtr)1;
    }

    /// <summary>
    /// The HCURSOR the per-HWND WM_SETCURSOR path applies over this control's client area: the same
    /// resolution the retained-mode window runs, so directional, No, None and custom cursors work
    /// for HWND-hosted controls too. Arrow is loaded rather than deferred, as the old switch did,
    /// because a child HWND's class cursor is not guaranteed to be one.
    /// </summary>
    internal IntPtr ResolveClientCursorHandle()
    {
        var resolution = Window.ResolveCursorTarget(NativeConstants.HTCLIENT, hasTitleBar: false, Cursor, CustomCursor?.Handle);
        return resolution.CustomHandle ?? Window.StockCursorHandle(resolution.StockId ?? NativeConstants.IDC_ARROW);
    }
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~CursorMappingTests|FullyQualifiedName~WindowCursorTests|FullyQualifiedName~ListBoxCursorTests|FullyQualifiedName~TreeViewRenameCursorTests|FullyQualifiedName~SignaturePadTests"; dotnet build-server shutdown`
Expected: PASS.

- [ ] **Step 5: Format and commit**

```powershell
csharpier format .
git add src/Darkraise.Win32UI/Controls/Control.cs tests/Darkraise.Tests/Win32UI/CursorMappingTests.cs
git commit -m "fix(win32ui): map every cursor for HWND controls"
```

---

### Task 4: `ApplyCursor` replaces `SyncConnectCursor`; hover rows 1-7 and 36 at rest; `ClearHover`/`PruneHover` restore

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Cursors.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Hover.cs:66-126` (`UpdateHover` and `SyncConnectCursor`), `:158-184` (`ClearHover`), `:236-250` (`PruneHover` tail)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphCursorTests.cs` (new)

**Interfaces:**
- Consumes: `Options.Cursors` (Task 1); `Window.RefreshCursor()` (Task 2); `HostFor(GraphNode)`; `OverlayChildAt`, `HandleAt`, `EdgeAt`, `NodeAt`, `ConnectAffordanceAt`; `_lastPointerX`/`_lastPointerY` (`NodeGraph.AutoPan.cs:23-25`).
- Produces (all `private` on `NodeGraph`, in `NodeGraph.Cursors.cs` unless noted):
  - `readonly record struct HoverTargets(Control? OverlayChild, (GraphNode Node, GraphHandle Handle)? Handle, GraphEdge? Edge, GraphNode? Node, GraphNode? Connect)` (in `NodeGraph.Hover.cs`)
  - `HoverTargets ResolveHoverTargets(int x, int y)` (in `NodeGraph.Hover.cs`)
  - `void ApplyCursor(GraphCursor cursor, GraphNodeHost? host)`
  - `GraphCursor ResolveHoverCursor(int x, int y, in HoverTargets targets)` — Task 5 replaces its body with the full order; Task 10 inserts the draw-armed line.
  - `HoverTargets ApplyHoverCursor(int x, int y)`
  - `void RestoreCursor()` — every teardown in Tasks 7-10 calls it before `ReleaseMouseCapture()`.
  - `GraphNodeHost? HoveredHost { get; }` — the host of `_hoveredNode`, or null; `Begin*` calls in Tasks 7-10 pass it.

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphCursorTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphCursorTests
{
    public NodeGraphCursorTests() => ThemeManager.Initialize();

    // ── Fixtures ──

    /// <summary>
    /// a (0,0) 100x50 and b (300,200) 100x50 with a straight edge "e" from a's out port (100,25) to
    /// b's in port (300,225). Zoom 1, no pan: screen and graph coordinates coincide.
    /// </summary>
    private static NodeGraph EdgeGraph()
    {
        var graph = NodeGraphEdgeStyleTests.TwoNodes();
        graph.SetDragThresholdForTests(4, 4);
        return graph;
    }

    private static NodeGraph BlankCanvas(CanvasDragMode mode = CanvasDragMode.Marquee)
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.SetDragThresholdForTests(4, 4);
        graph.Options.Interaction.CanvasDragMode = mode;
        return graph;
    }

    /// <summary>One node "a" at (100,100) 100x50, selected and resizable, so its six grips are live.</summary>
    private static NodeGraph ResizableNode()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.SetDragThresholdForTests(4, 4);
        var node = new GraphNode
        {
            Id = "a",
            X = 100f,
            Y = 100f,
            Width = 100f,
            Height = 50f,
            Resizable = true,
        };
        graph.Nodes.Add(node);
        graph.SelectNode(node);
        return graph;
    }

    private static GraphNodeHost HostOf(NodeGraph graph, string id) => graph.HostFor(graph.Nodes[id]!)!;

    private static GraphPoint Port(NodeGraph graph, string id, HandleKind kind)
    {
        var node = graph.Nodes[id]!;
        return graph.HandlePosition(node, node.Handles.First(h => h.Kind == kind));
    }

    private static void Hover(NodeGraph graph, GraphPoint p) => graph.UpdateHover((int)MathF.Round(p.X), (int)MathF.Round(p.Y));

    private static byte[] SolidBgra(int w, int h)
    {
        var buf = new byte[w * h * 4];
        for (int i = 0; i < buf.Length; i += 4)
        {
            buf[i + 2] = 0xFF;
            buf[i + 3] = 0xFF;
        }
        return buf;
    }

    // ── At rest: rows 1-7 and 36 ──

    [Fact]
    public void BlankCanvasReadsIdle()
    {
        var graph = EdgeGraph();

        graph.UpdateHover(600, 500);

        Assert.Equal(CursorType.Arrow, graph.Cursor);
        Assert.Null(graph.CustomCursor);
    }

    [Fact]
    public void ANodeBodyReadsNodeHoverOnTheCanvasAndTheHost()
    {
        var graph = EdgeGraph();
        graph.Options.Cursors.NodeHover = new GraphCursor(CursorType.SizeAll);

        graph.UpdateHover(50, 40);

        Assert.Equal(CursorType.SizeAll, graph.Cursor);
        Assert.Equal(CursorType.SizeAll, HostOf(graph, "a").Cursor);
    }

    [Fact]
    public void APortReadsPortOnTheCanvasAndTheHost()
    {
        var graph = EdgeGraph();

        Hover(graph, Port(graph, "a", HandleKind.Target));

        Assert.NotNull(graph.HoveredHandle);
        Assert.Equal(CursorType.Hand, graph.Cursor);
        Assert.Equal(CursorType.Hand, HostOf(graph, "a").Cursor);
    }

    /// <summary>The band is the strip inside the outline; (150,104) is four units under a's top edge and clear of both ports.</summary>
    [Fact]
    public void ThePerimeterBandReadsPort()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.PerimeterHover);

        graph.UpdateHover(150, 104);

        Assert.Same(graph.Nodes["a"], graph.HoveredConnectNode);
        Assert.Equal(CursorType.Hand, graph.Cursor);
        Assert.Equal(CursorType.Hand, NodeGraphCenterConnectTests.HostOf(graph, "a").Cursor);
    }

    /// <summary>(150,75) is a quarter of the way along the straight route from (100,25) to (300,225).</summary>
    [Fact]
    public void AnEdgeReadsEdge()
    {
        var graph = EdgeGraph();

        graph.UpdateHover(150, 75);

        Assert.Same(graph.Edges["e"], graph.HoveredEdge);
        Assert.Equal(CursorType.Hand, graph.Cursor);
    }

    [Fact]
    public void AConsumerOverrideOfASlotIsHonoured()
    {
        var graph = EdgeGraph();
        graph.Options.Cursors.Edge = new GraphCursor(CursorType.Cross);

        graph.UpdateHover(150, 75);

        Assert.Equal(CursorType.Cross, graph.Cursor);
    }

    [Fact]
    public void ACustomCursorInASlotReachesTheCanvasAndTheHostAndLeavesWithThePointer()
    {
        var graph = EdgeGraph();
        using var custom = CustomCursor.FromBgra(SolidBgra(16, 16), 16, 16, 0, 0);
        graph.Options.Cursors.Port = new GraphCursor(CursorType.Hand, custom);

        Hover(graph, Port(graph, "a", HandleKind.Target));

        Assert.Same(custom, graph.CustomCursor);
        Assert.Same(custom, HostOf(graph, "a").CustomCursor);

        graph.UpdateHover(600, 500);

        Assert.Null(graph.CustomCursor);
        Assert.Null(HostOf(graph, "a").CustomCursor);
    }

    /// <summary>A locked graph offers nothing to press but a pan, so at rest it reads Idle even over a port.</summary>
    [Fact]
    public void ALockedGraphReadsIdleOverAPort()
    {
        var graph = EdgeGraph();
        graph.Options.Interaction.Interactive = false;

        Hover(graph, Port(graph, "a", HandleKind.Target));

        Assert.Equal(CursorType.Arrow, graph.Cursor);
        Assert.Equal(CursorType.Arrow, HostOf(graph, "a").Cursor);
    }

    // ── Leaving and pruning ──

    [Fact]
    public void LeavingTheCanvasRestoresIdleOnTheCanvasAndTheHost()
    {
        var graph = EdgeGraph();
        Hover(graph, Port(graph, "a", HandleKind.Target));

        graph.OnMouseLeave();

        Assert.Equal(CursorType.Arrow, graph.Cursor);
        Assert.Equal(CursorType.Arrow, HostOf(graph, "a").Cursor);
    }

    [Fact]
    public void RemovingTheHoveredNodeRestoresIdle()
    {
        var graph = EdgeGraph();
        Hover(graph, Port(graph, "a", HandleKind.Target));
        Assert.Equal(CursorType.Hand, graph.Cursor);

        graph.Nodes.Remove(graph.Nodes["a"]!);

        Assert.Null(graph.HoveredHandle);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    /// <summary>
    /// The cursor is applied on every move, not only on a hover change: a move from a's port to a's
    /// body changes no hover object of interest to HoverChanged's subscribers when the handle is
    /// the only difference, yet the cursor must still flip.
    /// </summary>
    [Fact]
    public void MovingWithinTheSameNodeStillUpdatesTheCursor()
    {
        var graph = EdgeGraph();
        int hoverChanges = 0;
        graph.HoverChanged += (_, _) => hoverChanges++;

        Hover(graph, Port(graph, "a", HandleKind.Target));
        int afterPort = hoverChanges;
        graph.UpdateHover(50, 40);

        Assert.Equal(CursorType.Arrow, graph.Cursor);
        Assert.Equal(CursorType.Arrow, HostOf(graph, "a").Cursor);
        Assert.Equal(afterPort + 1, hoverChanges);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCursorTests"; dotnet build-server shutdown`
Expected: the build succeeds and these FAIL: `ANodeBodyReadsNodeHoverOnTheCanvasAndTheHost` (Arrow, the slot is ignored), `AnEdgeReadsEdge` (Arrow), `AConsumerOverrideOfASlotIsHonoured` (Arrow), `ACustomCursorInASlotReachesTheCanvasAndTheHostAndLeavesWithThePointer` (null), `ALockedGraphReadsIdleOverAPort` (Hand), `LeavingTheCanvasRestoresIdleOnTheCanvasAndTheHost` (Hand), `RemovingTheHoveredNodeRestoresIdle` (Hand). The others pass already and pin today's behaviour.

- [ ] **Step 3: Add the cursor partial**

Create `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Cursors.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    /// <summary>The host the cursor was last written to, so the next write can put it back to Arrow.</summary>
    private GraphNodeHost? _cursorHost;

    /// <summary>The host of the hovered node, or null: what a gesture that starts from the hover state hands to <see cref="ApplyCursor"/>.</summary>
    private GraphNodeHost? HoveredHost => _hoveredNode is { } node ? HostFor(node) : null;

    /// <summary>
    /// Write a cursor to the canvas and to the host under the pointer, then apply it at once when a
    /// gesture holds the capture. Both controls get it because the two split the affordances: a
    /// port straddles the node's edge, so its outer half is over the canvas while its inner half and
    /// the whole centre disc are over the host, and WM_SETCURSOR reads whichever control the pointer
    /// is deepest in. The host written last is reset first, so a move from one node's port straight
    /// onto another's body does not strand a hand cursor behind it.
    /// </summary>
    private void ApplyCursor(GraphCursor cursor, GraphNodeHost? host)
    {
        Cursor = cursor.Type;
        CustomCursor = cursor.Custom;

        if (_cursorHost is { } previous && !ReferenceEquals(previous, host))
        {
            previous.Cursor = CursorType.Arrow;
            previous.CustomCursor = null;
        }

        if (host is not null)
        {
            host.Cursor = cursor.Type;
            host.CustomCursor = cursor.Custom;
        }

        _cursorHost = host;

        // Windows sends no WM_SETCURSOR while the mouse is captured, and every gesture captures.
        (OwnerWindow ?? FindOwnerWindow())?.RefreshCursor();
    }

    /// <summary>Resolve and write the at-rest cursor for a canvas point; the targets go back to the caller so hover can compare them.</summary>
    private HoverTargets ApplyHoverCursor(int x, int y)
    {
        var targets = ResolveHoverTargets(x, y);
        ApplyCursor(ResolveHoverCursor(x, y, targets), targets.Node is null ? null : HostFor(targets.Node));
        return targets;
    }

    /// <summary>
    /// The at-rest cursor for whatever is under the pointer's last position. Every gesture end and
    /// every prune comes here, before the capture is released so the refresh still reaches the
    /// screen; the next real move re-resolves anyway.
    /// </summary>
    private void RestoreCursor() => ApplyHoverCursor(_lastPointerX, _lastPointerY);

    /// <summary>
    /// The at-rest cursor for a point, in the order the press path tests the same things. The
    /// overlay's buttons and the minimap are hit-test targets of their own and carry their own
    /// cursors; a pointer resolved to another overlay child (a toolbar's reach strip) is over
    /// chrome, not canvas, and reads Idle.
    /// </summary>
    private GraphCursor ResolveHoverCursor(int x, int y, in HoverTargets targets)
    {
        var cursors = Options.Cursors;
        if (targets.OverlayChild is not null)
            return cursors.Idle;

        // A locked graph offers nothing to press but a pan, and the pan cursor arrives with the press.
        if (!Options.Interaction.Interactive)
            return cursors.Idle;

        if (targets.Handle is not null)
            return cursors.Port;
        if (targets.Edge is not null)
            return cursors.Edge;
        if (targets.Connect is not null)
            return cursors.Port;
        if (targets.Node is not null)
            return cursors.NodeHover;
        return cursors.Idle;
    }
}
```

(`x` and `y` are unused in this version; Task 5 uses them for the grip queries. The compiler does not warn on unused parameters.)

- [ ] **Step 4: Rewire hover**

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Hover.cs`, replace the whole of `UpdateHover` **and** the whole of `SyncConnectCursor` (its doc comment included, lines 61-126) with:

```csharp
    /// <summary>What the pointer is over, in one shot: the fields <see cref="UpdateHover"/> compares and the cursor resolution reads.</summary>
    private readonly record struct HoverTargets(
        Control? OverlayChild,
        (GraphNode Node, GraphHandle Handle)? Handle,
        GraphEdge? Edge,
        GraphNode? Node,
        GraphNode? Connect
    );

    /// <summary>
    /// Resolve what the pointer is over, in the same precedence the press path uses: overlay chrome
    /// beats a handle, which beats an edge, which beats a node.
    /// </summary>
    private HoverTargets ResolveHoverTargets(int x, int y)
    {
        var overlayChild = OverlayChildAt(x, y);
        var handle = overlayChild is null ? HandleAt(x, y) : null;
        var edge = overlayChild is null && handle is null ? EdgeAt(x, y) : null;
        var node = overlayChild is null && handle is null && edge is null ? NodeAt(x, y) : handle?.Node;

        // Resolved from the node the pointer is already over rather than by its own scan, for the
        // same reason the press path scopes it: a large node's disc under a small node stacked on it
        // must not claim the pointer.
        var connect =
            node is not null && overlayChild is null && handle is null && ConnectAffordanceAt(node, x, y) is not null
                ? node
                : null;

        return new HoverTargets(overlayChild, handle, edge, node, connect);
    }

    /// <summary>
    /// Track the idle pointer. Raises at most once per real change, because it drives both repaints
    /// and toolbar lifetime and a per-move event would thrash both. The cursor, by contrast, is
    /// written on every move: the grips that decide it sit inside the hovered objects, so the
    /// pointer crosses one without any of them changing.
    /// </summary>
    internal void UpdateHover(int x, int y)
    {
        // Recorded here as well as by the auto-pan tracker, so a gesture that ends without a further
        // move (a click) restores the cursor for where the pointer actually is.
        _lastPointerX = x;
        _lastPointerY = y;

        var targets = ApplyHoverCursor(x, y);

        bool changed =
            !ReferenceEquals(targets.OverlayChild, HoveredOverlayControl)
            || !ReferenceEquals(targets.Node, _hoveredNode)
            || !ReferenceEquals(targets.Edge, _hoveredEdge)
            || !ReferenceEquals(targets.Handle?.Handle, _hoveredHandle?.Handle)
            || !ReferenceEquals(targets.Connect, _hoveredConnectNode);

        if (!changed)
            return;

        var previousNode = _hoveredNode;
        HoveredOverlayControl = targets.OverlayChild;
        _hoveredNode = targets.Node;
        _hoveredEdge = targets.Edge;
        _hoveredHandle = targets.Handle;
        _hoveredConnectNode = targets.Connect;
        RestyleHoverHosts(previousNode, targets.Node);
        SyncNodeToolbars();
        SyncEdgeToolbars();
        Invalidate();
        HoverChanged?.Invoke(this, EventArgs.Empty);
    }
```

In `ClearHover`, insert as the **first** statement (before the early-return `if`):

```csharp
        // Ahead of the early return: a grip or an annotation band sets a cursor without hovering
        // any object, so the pointer can leave with every field null and the cursor still set.
        ApplyCursor(Options.Cursors.Idle, null);
```

In `PruneHover`, directly after `RestyleHoverHosts(previousNode, _hoveredNode);` insert:

```csharp
        RestoreCursor();
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCursorTests|FullyQualifiedName~NodeGraphConnectAffordancePaintTests|FullyQualifiedName~NodeGraphHover|FullyQualifiedName~NodeGraphCenterConnectTests|FullyQualifiedName~NodeGraphPerimeter|FullyQualifiedName~NodeGraphToolbar|FullyQualifiedName~NodeGraphAutoPan"; dotnet build-server shutdown`
Expected: PASS. `NodeGraphConnectAffordancePaintTests` lines 282-326 (Hand on disc and port, Arrow on body, Arrow after leaving the disc) pass unchanged: they map to the `Handle`/`Connect` → `Port` and `Node` → `NodeHover` arms with their default values.

- [ ] **Step 6: Format and commit**

```powershell
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Cursors.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Hover.cs tests/Darkraise.Tests/Win32UI/NodeGraphCursorTests.cs
git commit -m "feat(nodegraph): resolve hover cursors via options"
```

---

### Task 5: Hover cursors for the press-only grips (rows 8-15)

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Cursors.cs` (`ResolveHoverCursor`; add `ResizeCursorFor`, `AnnotationResizeCursorFor`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphCursorTests.cs`

**Interfaces:**
- Consumes: `ReconnectTargetAt(float, float)` → `(GraphEdge Edge, bool AtEnd)?`; `WaypointGripAt(float, float)` → `(GraphEdge Edge, int Index, bool IsMidpoint)?`; `ResizeHandleAt(float, float)` → `(GraphNode Node, GraphResizeHandle Handle)?`; `AnnotationHandleAt(float, float)` → `(GraphAnnotation Annotation, GraphAnnotationHandle Handle)?`; `AnnotationAt(float, float)` → `GraphAnnotation?`.
- Produces: `private GraphCursor ResizeCursorFor(GraphResizeHandle handle)` and `private GraphCursor AnnotationResizeCursorFor(GraphAnnotationHandle handle)` — Tasks 9 and 10 use them for the gesture cursors.

- [ ] **Step 1: Write the failing tests**

Append inside the `NodeGraphCursorTests` class (before its closing brace):

```csharp
    // ── Press-only grips at rest: rows 8-15 ──

    /// <summary>The endpoint of a selected edge sits on b's in port; the reconnect grip must win over the port.</summary>
    [Fact]
    public void AReconnectGripOnASelectedEdgeReadsReconnect()
    {
        var graph = EdgeGraph();
        graph.SelectEdge(graph.Edges["e"]!);

        Hover(graph, Port(graph, "b", HandleKind.Target));

        Assert.Equal(CursorType.SizeAll, graph.Cursor);
        Assert.Equal(CursorType.SizeAll, HostOf(graph, "b").Cursor);
    }

    [Fact]
    public void AnUnselectedEdgesEndpointStillReadsPort()
    {
        var graph = EdgeGraph();

        Hover(graph, Port(graph, "b", HandleKind.Target));

        Assert.Equal(CursorType.Hand, graph.Cursor);
    }

    [Fact]
    public void AFilledWaypointGripReadsWaypoint()
    {
        var graph = EdgeGraph();
        var edge = graph.Edges["e"]!;
        edge.Waypoints.Add(new GraphPoint(200f, 60f));
        graph.SelectEdge(edge);

        graph.UpdateHover(200, 60);

        Assert.Equal(CursorType.SizeAll, graph.Cursor);
    }

    /// <summary>(200,125) is the midpoint of the straight route; the hollow grip beats the edge stroke under it.</summary>
    [Fact]
    public void AMidpointGripReadsWaypointInsert()
    {
        var graph = EdgeGraph();
        graph.SelectEdge(graph.Edges["e"]!);

        graph.UpdateHover(200, 125);

        Assert.Equal(CursorType.Cross, graph.Cursor);
    }

    [Theory]
    [InlineData(GraphResizeHandle.Top, CursorType.SizeNS)]
    [InlineData(GraphResizeHandle.Bottom, CursorType.SizeNS)]
    [InlineData(GraphResizeHandle.TopLeft, CursorType.SizeNWSE)]
    [InlineData(GraphResizeHandle.BottomRight, CursorType.SizeNWSE)]
    [InlineData(GraphResizeHandle.TopRight, CursorType.SizeNESW)]
    [InlineData(GraphResizeHandle.BottomLeft, CursorType.SizeNESW)]
    public void AResizeGripReadsItsDirection(GraphResizeHandle handle, CursorType expected)
    {
        var graph = ResizableNode();

        Hover(graph, NodeGraph.ResizeHandlePosition(graph.Nodes["a"]!, handle));

        Assert.Equal(expected, graph.Cursor);
        Assert.Equal(expected, HostOf(graph, "a").Cursor);
    }

    [Fact]
    public void AnUnselectedNodesCornerReadsNodeHover()
    {
        var graph = ResizableNode();
        graph.ClearSelection();

        graph.UpdateHover(100, 100);

        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Theory]
    [InlineData(102, 200)] // left border band
    [InlineData(250, 104)] // caption band along the top
    public void AnAnnotationBorderOrCaptionBandReadsAnnotation(int x, int y)
    {
        var (graph, _) = NodeGraphAnnotationGestureTests.Selected();

        graph.UpdateHover(x, y);

        Assert.Equal(CursorType.SizeAll, graph.Cursor);
    }

    [Theory]
    [InlineData(GraphAnnotationHandle.TopLeft, CursorType.SizeNWSE)]
    [InlineData(GraphAnnotationHandle.BottomRight, CursorType.SizeNWSE)]
    [InlineData(GraphAnnotationHandle.TopRight, CursorType.SizeNESW)]
    [InlineData(GraphAnnotationHandle.BottomLeft, CursorType.SizeNESW)]
    public void AnAnnotationCornerReadsItsDirection(GraphAnnotationHandle handle, CursorType expected)
    {
        var (graph, annotation) = NodeGraphAnnotationGestureTests.Selected();

        Hover(graph, NodeGraph.AnnotationHandlePosition(annotation, handle));

        Assert.Equal(expected, graph.Cursor);
    }

    [Fact]
    public void ALockedGraphReadsIdleOverAResizeGrip()
    {
        var graph = ResizableNode();
        graph.Options.Interaction.Interactive = false;

        Hover(graph, NodeGraph.ResizeHandlePosition(graph.Nodes["a"]!, GraphResizeHandle.Top));

        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCursorTests"; dotnet build-server shutdown`
Expected: FAIL — `AReconnectGripOnASelectedEdgeReadsReconnect` (Hand), `AFilledWaypointGripReadsWaypoint` (Arrow), `AMidpointGripReadsWaypointInsert` (Hand, the edge), all six `AResizeGripReadsItsDirection` cases (Arrow), both `AnAnnotationBorderOrCaptionBandReadsAnnotation` cases (Arrow), all four `AnAnnotationCornerReadsItsDirection` cases (Arrow). `AnUnselectedEdgesEndpointStillReadsPort`, `AnUnselectedNodesCornerReadsNodeHover` and `ALockedGraphReadsIdleOverAResizeGrip` pass already.

- [ ] **Step 3: Extend the resolution**

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Cursors.cs`, replace the whole `ResolveHoverCursor` method with:

```csharp
    /// <summary>
    /// The at-rest cursor for a point, in the order <c>PressCanvas</c> tests the same things, so the
    /// pointer says what a press will do before the user commits to it. The overlay's buttons and
    /// the minimap are hit-test targets of their own and carry their own cursors; a pointer resolved
    /// to another overlay child (a toolbar's reach strip) is over chrome, not canvas, and reads Idle.
    /// </summary>
    private GraphCursor ResolveHoverCursor(int x, int y, in HoverTargets targets)
    {
        var cursors = Options.Cursors;
        if (targets.OverlayChild is not null)
            return cursors.Idle;

        // A locked graph offers nothing to press but a pan, and the pan cursor arrives with the press.
        if (!Options.Interaction.Interactive)
            return cursors.Idle;

        if (ReconnectTargetAt(x, y) is not null)
            return cursors.Reconnect;
        if (WaypointGripAt(x, y) is { } grip)
            return grip.IsMidpoint ? cursors.WaypointInsert : cursors.Waypoint;
        if (targets.Handle is not null)
            return cursors.Port;
        if (ResizeHandleAt(x, y) is { } resize)
            return ResizeCursorFor(resize.Handle);
        if (targets.Edge is not null)
            return cursors.Edge;
        if (targets.Connect is not null)
            return cursors.Port;
        if (targets.Node is not null)
            return cursors.NodeHover;
        if (AnnotationHandleAt(x, y) is { } corner)
            return AnnotationResizeCursorFor(corner.Handle);
        if (AnnotationAt(x, y) is not null)
            return cursors.Annotation;
        return cursors.Idle;
    }

    private GraphCursor ResizeCursorFor(GraphResizeHandle handle) =>
        handle switch
        {
            GraphResizeHandle.Top or GraphResizeHandle.Bottom => Options.Cursors.ResizeNS,
            GraphResizeHandle.TopLeft or GraphResizeHandle.BottomRight => Options.Cursors.ResizeNWSE,
            _ => Options.Cursors.ResizeNESW,
        };

    private GraphCursor AnnotationResizeCursorFor(GraphAnnotationHandle handle) =>
        handle is GraphAnnotationHandle.TopLeft or GraphAnnotationHandle.BottomRight
            ? Options.Cursors.AnnotationResizeNWSE
            : Options.Cursors.AnnotationResizeNESW;
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCursorTests|FullyQualifiedName~NodeGraphConnectAffordancePaintTests|FullyQualifiedName~NodeGraphReconnectTests|FullyQualifiedName~NodeGraphWaypointTests|FullyQualifiedName~NodeGraphResizeTests|FullyQualifiedName~NodeGraphAnnotation"; dotnet build-server shutdown`
Expected: PASS.

- [ ] **Step 5: Format and commit**

```powershell
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Cursors.cs tests/Darkraise.Tests/Win32UI/NodeGraphCursorTests.cs
git commit -m "feat(nodegraph): hover cursors for press grips"
```

---

### Task 6: The minimap's cursor (row 17)

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphMinimap.cs:30-37` (constructor)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Options.cs:13-27` (`ReconciledOptions`) and `:163-179` (new arm after the `ShowMinimap` arm)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphCursorTests.cs`

**Interfaces:**
- Consumes: `Options.Cursors.Minimap`; `NodeGraph._minimap` / `MinimapForTests` (`NodeGraph.Overlay.cs:40-41`); `OnOptionChanged(string)`.
- Produces: `GraphMinimap.Cursor`/`CustomCursor` follow the `Minimap` slot at construction, on a slot write, and on `Options` replacement.

The spec places row 17 in `OverlayChildAt`, but `GraphMinimap` is a hit-test-visible control that receives its own mouse moves (`GraphMinimap.cs:153-166`) and never forwards them to the canvas, so `UpdateHover` does not run over it and `WM_SETCURSOR` reads the minimap's own `Cursor`. The slot is therefore written onto the minimap control itself (see Deviations).

- [ ] **Step 1: Write the failing tests**

Append inside the `NodeGraphCursorTests` class:

```csharp
    // ── The minimap owns its cursor: row 17 ──

    [Fact]
    public void TheMinimapCarriesTheMinimapSlot()
    {
        var graph = BlankCanvas();
        graph.Options.Chrome.ShowMinimap = true;

        Assert.Equal(CursorType.Hand, graph.MinimapForTests!.Cursor);
    }

    [Fact]
    public void WritingTheMinimapSlotReachesALiveMinimap()
    {
        var graph = BlankCanvas();
        graph.Options.Chrome.ShowMinimap = true;
        using var custom = CustomCursor.FromBgra(SolidBgra(16, 16), 16, 16, 0, 0);

        graph.Options.Cursors.Minimap = new GraphCursor(CursorType.SizeAll, custom);

        Assert.Equal(CursorType.SizeAll, graph.MinimapForTests!.Cursor);
        Assert.Same(custom, graph.MinimapForTests!.CustomCursor);
    }

    [Fact]
    public void ReplacingOptionsCarriesTheMinimapSlotOntoAnExistingMinimap()
    {
        var graph = BlankCanvas();
        graph.Options.Chrome.ShowMinimap = true;
        var minimap = graph.MinimapForTests!;

        graph.Options = new GraphOptions { Chrome = { ShowMinimap = true }, Cursors = { Minimap = new GraphCursor(CursorType.Cross) } };

        Assert.Same(minimap, graph.MinimapForTests);
        Assert.Equal(CursorType.Cross, minimap.Cursor);
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCursorTests"; dotnet build-server shutdown`
Expected: FAIL — all three (`Arrow` instead of Hand / SizeAll / Cross).

- [ ] **Step 3: Wire the slot to the minimap**

In `src/Darkraise.Win32UI/Controls/NodeGraph/GraphMinimap.cs`, in the constructor after `Height = DefaultHeight;` add:

```csharp
        Cursor = graph.Options.Cursors.Minimap.Type;
        CustomCursor = graph.Options.Cursors.Minimap.Custom;
```

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Options.cs`, append to `ReconciledOptions` after `nameof(GraphChromeOptions.MinimapPosition),`:

```csharp
        nameof(GraphCursorOptions.Minimap),
```

and in `OnOptionChanged`, directly after the `case nameof(GraphChromeOptions.ShowMinimap): ... break;` arm, add:

```csharp
            case nameof(GraphCursorOptions.Minimap):
                // The minimap is a hit-test target of its own, so the slot lives on that control; the
                // other slots are read at resolve time and need no replay.
                if (_minimap is { } minimap)
                {
                    minimap.Cursor = Options.Cursors.Minimap.Type;
                    minimap.CustomCursor = Options.Cursors.Minimap.Custom;
                }
                break;
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCursorTests|FullyQualifiedName~GraphOptionsWiringTests|FullyQualifiedName~NodeGraphPanelTests|FullyQualifiedName~NodeGraphMinimap"; dotnet build-server shutdown`
Expected: PASS.

- [ ] **Step 5: Format and commit**

```powershell
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/GraphMinimap.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Options.cs tests/Darkraise.Tests/Win32UI/NodeGraphCursorTests.cs
git commit -m "feat(nodegraph): minimap cursor from options"
```

---

### Task 7: Node drag, pan and marquee cursors (rows 18-22, 36 while panning)

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeDrag.cs:127-131` (`BeginNodeDrag` tail) and `:213-232` (`CancelNodeDrag`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.DragMode.cs:48-58` (`BeginPan`) and `:65-88` (`EndPan`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Selection.cs:275-285` (`BeginMarquee`) and `:303-310` (`CancelMarquee`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs:665-680` (`OnMouseUp` DraggingNodes branch) and `:695-704` (Marquee branch)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphCursorTests.cs`

**Interfaces:**
- Consumes: `ApplyCursor`, `RestoreCursor`, `HoveredHost` (Task 4); `Options.Cursors.NodeDrag` / `.Pan` / `.Marquee`.
- Produces: nothing new; the pattern every later gesture task repeats — `ApplyCursor(...)` as the last statement of `Begin*` (after `CaptureMouse()`), `RestoreCursor()` immediately before each `ReleaseMouseCapture()`.

Row 18 (press pending on a node) and row 20 (drag over an attach candidate) need no code: the press leaves the hover cursor as it is, and the attachment code has no drop-candidate state to key a cursor on.

- [ ] **Step 1: Write the failing tests**

Append inside the `NodeGraphCursorTests` class:

```csharp
    // ── Node drag, pan, marquee: rows 18-22 and 36 ──

    [Fact]
    public void APendingPressLeavesTheHoverCursorAlone()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Ports);
        graph.UpdateHover(108, 105);

        NodeGraphCenterConnectTests.PressAt(graph, "a", 108f, 105f);

        Assert.Equal(NodeGraph.InteractionMode.PressPending, graph.CurrentModeForTests);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Fact]
    public void PromotingAPressToADragAppliesNodeDragToTheCanvasAndTheHost()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Ports);
        graph.UpdateHover(108, 105);
        NodeGraphCenterConnectTests.PressAt(graph, "a", 108f, 105f);

        graph.OnMouseMove(128, 125);

        Assert.Equal(NodeGraph.InteractionMode.DraggingNodes, graph.CurrentModeForTests);
        Assert.Equal(CursorType.SizeAll, graph.Cursor);
        Assert.Equal(CursorType.SizeAll, NodeGraphCenterConnectTests.HostOf(graph, "a").Cursor);
    }

    [Fact]
    public void ReleasingADragRestoresTheHoverCursor()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Ports);
        graph.UpdateHover(108, 105);
        NodeGraphCenterConnectTests.PressAt(graph, "a", 108f, 105f);
        graph.OnMouseMove(128, 125);

        graph.OnMouseUp(MouseButton.Left, 128, 125);

        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
        Assert.Equal(CursorType.Arrow, NodeGraphCenterConnectTests.HostOf(graph, "a").Cursor);
    }

    [Fact]
    public void EscapeDuringADragRestoresTheHoverCursor()
    {
        var graph = EdgeGraph();
        graph.BeginNodeDragForTests(graph.Nodes["a"]!, 50, 40);
        graph.OnMouseMove(70, 60);
        Assert.Equal(CursorType.SizeAll, graph.Cursor);

        graph.HandleKeyForTests(0x1B, shift: false);

        Assert.Equal(CursorType.Arrow, graph.Cursor);
        Assert.Equal(CursorType.Arrow, HostOf(graph, "a").Cursor);
    }

    [Fact]
    public void ACustomNodeDragCursorReachesTheCanvasAndLeavesOnRelease()
    {
        var graph = EdgeGraph();
        using var custom = CustomCursor.FromBgra(SolidBgra(16, 16), 16, 16, 0, 0);
        graph.Options.Cursors.NodeDrag = new GraphCursor(CursorType.SizeAll, custom);

        graph.BeginNodeDragForTests(graph.Nodes["a"]!, 50, 40);
        Assert.Same(custom, graph.CustomCursor);
        Assert.Same(custom, HostOf(graph, "a").CustomCursor);

        graph.OnMouseUp(MouseButton.Left, 50, 40);
        Assert.Null(graph.CustomCursor);
        Assert.Null(HostOf(graph, "a").CustomCursor);
    }

    [Theory]
    [InlineData(MouseButton.Left)]
    [InlineData(MouseButton.Middle)]
    [InlineData(MouseButton.Right)]
    public void PanningAppliesPanAndReleaseRestoresIdle(MouseButton button)
    {
        var graph = BlankCanvas(CanvasDragMode.Pan);
        graph.UpdateHover(100, 100);

        graph.OnMouseDownForTests(button, 100, 100);
        Assert.Equal(NodeGraph.InteractionMode.Panning, graph.CurrentModeForTests);
        Assert.Equal(CursorType.SizeAll, graph.Cursor);

        graph.OnMouseMove(140, 130);
        graph.OnMouseUp(button, 140, 130);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Fact]
    public void ASpacePanFromAHostAppliesPanToTheHost()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Ports);
        graph.UpdateHover(108, 105);
        var host = NodeGraphCenterConnectTests.HostOf(graph, "a");

        graph.OnHostPressedForTests(host, MouseButton.Left, 8, 5, space: true);

        Assert.Equal(NodeGraph.InteractionMode.Panning, graph.CurrentModeForTests);
        Assert.Equal(CursorType.SizeAll, host.Cursor);
    }

    [Fact]
    public void AConsumerPanCursorIsHonoured()
    {
        var graph = BlankCanvas(CanvasDragMode.Pan);
        graph.Options.Cursors.Pan = new GraphCursor(CursorType.Hand);

        graph.OnMouseDownForTests(MouseButton.Left, 100, 100);

        Assert.Equal(CursorType.Hand, graph.Cursor);
    }

    [Fact]
    public void ALockedGraphPansWithPanAndRestsWithIdle()
    {
        var graph = EdgeGraph();
        graph.Options.Interaction.Interactive = false;
        Hover(graph, Port(graph, "a", HandleKind.Target));
        Assert.Equal(CursorType.Arrow, graph.Cursor);

        graph.OnMouseDownForTests(MouseButton.Left, 0, 25);
        Assert.Equal(NodeGraph.InteractionMode.Panning, graph.CurrentModeForTests);
        Assert.Equal(CursorType.SizeAll, graph.Cursor);

        graph.OnMouseUp(MouseButton.Left, 0, 25);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Fact]
    public void AMarqueeAppliesMarqueeAndReleaseRestoresIdle()
    {
        var graph = BlankCanvas();
        graph.UpdateHover(100, 100);

        graph.OnMouseDownForTests(MouseButton.Left, 100, 100);
        Assert.Equal(NodeGraph.InteractionMode.Marquee, graph.CurrentModeForTests);
        Assert.Equal(CursorType.Cross, graph.Cursor);

        graph.OnMouseMove(200, 180);
        Assert.Equal(CursorType.Cross, graph.Cursor);

        graph.OnMouseUp(MouseButton.Left, 200, 180);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Fact]
    public void EscapeDuringAMarqueeRestoresIdle()
    {
        var graph = BlankCanvas();
        graph.UpdateHover(100, 100);
        graph.OnMouseDownForTests(MouseButton.Left, 100, 100);
        graph.OnMouseMove(200, 180);

        graph.HandleKeyForTests(0x1B, shift: false);

        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCursorTests"; dotnet build-server shutdown`
Expected: FAIL — `PromotingAPressToADragAppliesNodeDragToTheCanvasAndTheHost`, `EscapeDuringADragRestoresTheHoverCursor` (never SizeAll), `ACustomNodeDragCursorReachesTheCanvasAndLeavesOnRelease`, all three `PanningAppliesPanAndReleaseRestoresIdle` cases, `ASpacePanFromAHostAppliesPanToTheHost`, `AConsumerPanCursorIsHonoured`, `ALockedGraphPansWithPanAndRestsWithIdle`, `AMarqueeAppliesMarqueeAndReleaseRestoresIdle`. `APendingPressLeavesTheHoverCursorAlone`, `ReleasingADragRestoresTheHoverCursor` and `EscapeDuringAMarqueeRestoresIdle` pass already (Arrow throughout).

- [ ] **Step 3: Apply and restore around the three gestures**

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeDrag.cs`, at the end of `BeginNodeDrag`, after `CaptureMouse();` add:

```csharp
        ApplyCursor(Options.Cursors.NodeDrag, HostFor(node));
```

In `CancelNodeDrag`, replace

```csharp
        _mode = InteractionMode.None;
        ReleaseMouseCapture();
```

with

```csharp
        _mode = InteractionMode.None;
        RestoreCursor();
        ReleaseMouseCapture();
```

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.DragMode.cs`, at the end of `BeginPan`, after `CaptureMouse();` add:

```csharp
        ApplyCursor(Options.Cursors.Pan, HoveredHost);
```

In `EndPan`, replace

```csharp
        _mode = InteractionMode.None;
        ReleaseMouseCapture();
```

with

```csharp
        _mode = InteractionMode.None;
        RestoreCursor();
        ReleaseMouseCapture();
```

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Selection.cs`, at the end of `BeginMarquee`, after `CaptureMouse();` add:

```csharp
        ApplyCursor(Options.Cursors.Marquee, null);
```

In `CancelMarquee`, replace

```csharp
        _mode = InteractionMode.None;
        ReleaseMouseCapture();
```

with

```csharp
        _mode = InteractionMode.None;
        RestoreCursor();
        ReleaseMouseCapture();
```

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs`, in `OnMouseUp`, the DraggingNodes branch:

```csharp
            _mode = InteractionMode.None;
            ReleaseMouseCapture();
            EndNodeDrag();
            return;
```

becomes

```csharp
            _mode = InteractionMode.None;
            RestoreCursor();
            ReleaseMouseCapture();
            EndNodeDrag();
            return;
```

and the Marquee branch:

```csharp
            _mode = InteractionMode.None;
            ReleaseMouseCapture();
            CommitMarquee();
            return;
```

becomes

```csharp
            _mode = InteractionMode.None;
            RestoreCursor();
            ReleaseMouseCapture();
            CommitMarquee();
            return;
```

(The `PressPending` release branch and `PromoteToNodeDrag`'s bail-out release stay as they are: neither changed the cursor, so there is nothing to restore.)

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCursorTests|FullyQualifiedName~NodeGraphDragTests|FullyQualifiedName~NodeGraphDragModeTests|FullyQualifiedName~NodeGraphPanZoomTests|FullyQualifiedName~NodeGraphMarqueeTests|FullyQualifiedName~NodeGraphContextMenu|FullyQualifiedName~NodeGraphAutoPan"; dotnet build-server shutdown`
Expected: PASS.

- [ ] **Step 5: Format and commit**

```powershell
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeDrag.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.DragMode.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Selection.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs tests/Darkraise.Tests/Win32UI/NodeGraphCursorTests.cs
git commit -m "feat(nodegraph): drag, pan and marquee cursors"
```

---

### Task 8: Connection and reconnection cursors (rows 23-27)

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Connection.cs:49-67` (`BeginConnection`), `:69-78` (`UpdateConnection`), `:282-291` (`ResetConnectionState`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Reconnect.cs:68-87` (`BeginReconnect`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphCursorTests.cs`

**Interfaces:**
- Consumes: `ApplyCursor`, `RestoreCursor`, `HoveredHost` (Task 4); `_connectionSnap`, `_connectionSnapIsValid`; `Options.Cursors.ConnectFree` / `.ConnectValid` / `.ConnectInvalid`.
- Produces: `private GraphCursor ConnectionCursor { get; }` in `NodeGraph.Connection.cs` — the free/valid/invalid choice from the snap state.

Row 23 (connect press pending) needs no code: the press lands on an affordance the hover already painted `Port` for, and the promotion in `OnMouseMove` goes straight into `UpdateConnection`, which applies the connect cursor on that same move. `ResetConnectionState` is the single teardown for a valid drop, a rejected drop, a click without a drag, Escape, a stale prune, `CompleteReconnect` and `CancelReconnect`.

- [ ] **Step 1: Write the failing tests**

Append inside the `NodeGraphCursorTests` class:

```csharp
    // ── Connecting and reconnecting: rows 23-27 ──

    /// <summary>
    /// TwoCards(Ports): a's out port is (200,125), b's in port is (400,125). The snap radius is 20,
    /// so (300,125) snaps to nothing.
    /// </summary>
    [Fact]
    public void AConnectionStartsFreeThenFollowsTheSnap()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Ports);
        var source = graph.Nodes["a"]!;

        graph.BeginConnectionForTests(source, source.Handles.First(h => h.Kind == HandleKind.Source), 200, 125);
        Assert.Equal(CursorType.Cross, graph.Cursor);
        Assert.Equal(CursorType.Cross, NodeGraphCenterConnectTests.HostOf(graph, "a").Cursor);

        graph.UpdateConnectionForTests(300, 125);
        Assert.Null(graph.ConnectionSnapTargetForTests);
        Assert.Equal(CursorType.Cross, graph.Cursor);

        graph.UpdateConnectionForTests(400, 125);
        Assert.NotNull(graph.ConnectionSnapTargetForTests);
        Assert.True(graph.ConnectionSnapIsValidForTests);
        Assert.Equal(CursorType.Hand, graph.Cursor);
        Assert.Equal(CursorType.Hand, NodeGraphCenterConnectTests.HostOf(graph, "b").Cursor);
    }

    [Fact]
    public void ASnapTheHookRejectsReadsConnectInvalid()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Ports);
        graph.Options.Interaction.IsValidConnection = _ => false;
        var source = graph.Nodes["a"]!;
        graph.BeginConnectionForTests(source, source.Handles.First(h => h.Kind == HandleKind.Source), 200, 125);

        graph.UpdateConnectionForTests(400, 125);

        Assert.NotNull(graph.ConnectionSnapTargetForTests);
        Assert.False(graph.ConnectionSnapIsValidForTests);
        Assert.Equal(CursorType.No, graph.Cursor);
    }

    [Fact]
    public void DroppingAConnectionRestoresTheHoverCursor()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Ports);
        var source = graph.Nodes["a"]!;
        graph.BeginConnectionForTests(source, source.Handles.First(h => h.Kind == HandleKind.Source), 200, 125);
        graph.UpdateConnectionForTests(400, 125);

        graph.OnMouseUp(MouseButton.Left, 400, 125);

        // The pointer rests on b's in port after the drop, so the hover resolution says Port.
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        Assert.Equal(CursorType.Hand, graph.Cursor);
        Assert.Equal(CursorType.Hand, NodeGraphCenterConnectTests.HostOf(graph, "b").Cursor);
    }

    [Fact]
    public void CancellingAConnectionOverNothingRestoresIdle()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Ports);
        var source = graph.Nodes["a"]!;
        graph.BeginConnectionForTests(source, source.Handles.First(h => h.Kind == HandleKind.Source), 200, 125);
        graph.UpdateConnectionForTests(300, 300);

        graph.CancelConnectionForTests();

        Assert.Equal(CursorType.Arrow, graph.Cursor);
        Assert.Equal(CursorType.Arrow, NodeGraphCenterConnectTests.HostOf(graph, "a").Cursor);
    }

    [Fact]
    public void AConnectPressPendingKeepsTheHandUntilPromotion()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        graph.UpdateHover(150, 125);
        Assert.Equal(CursorType.Hand, graph.Cursor);

        NodeGraphCenterConnectTests.PressAt(graph, "a", 150f, 125f);
        Assert.Equal(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
        Assert.Equal(CursorType.Hand, graph.Cursor);

        graph.OnMouseMove(300, 125);
        Assert.True(graph.IsConnectingForTests);
        Assert.Equal(CursorType.Cross, graph.Cursor);
    }

    /// <summary>
    /// EdgeGraph: edge "e" a->b. Selecting it and pressing b's in port grabs the target end;
    /// dragging to blank canvas and back to the same port runs free then valid.
    /// </summary>
    [Fact]
    public void ReconnectingRunsTheConnectCursorsAndRestoresOnRelease()
    {
        var graph = EdgeGraph();
        graph.SelectEdge(graph.Edges["e"]!);
        var target = Port(graph, "b", HandleKind.Target);
        Hover(graph, target);

        graph.OnMouseDownForTests(MouseButton.Left, (int)target.X, (int)target.Y);
        Assert.Equal(NodeGraph.InteractionMode.Reconnecting, graph.CurrentModeForTests);
        Assert.Equal(CursorType.Cross, graph.Cursor);

        graph.OnMouseMove(600, 500);
        Assert.Equal(CursorType.Cross, graph.Cursor);

        graph.OnMouseMove((int)target.X, (int)target.Y);
        Assert.Equal(CursorType.Hand, graph.Cursor);

        graph.OnMouseUp(MouseButton.Left, (int)target.X, (int)target.Y);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);

        // Released on the still-selected edge's endpoint: the reconnect grip is what the pointer rests on.
        Assert.Equal(CursorType.SizeAll, graph.Cursor);
    }

    [Fact]
    public void EscapeDuringAReconnectRestoresTheHoverCursor()
    {
        var graph = EdgeGraph();
        graph.SelectEdge(graph.Edges["e"]!);
        var target = Port(graph, "b", HandleKind.Target);
        graph.OnMouseDownForTests(MouseButton.Left, (int)target.X, (int)target.Y);
        graph.OnMouseMove(600, 500);

        graph.HandleKeyForTests(0x1B, shift: false);

        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCursorTests"; dotnet build-server shutdown`
Expected: FAIL — `AConnectionStartsFreeThenFollowsTheSnap`, `ASnapTheHookRejectsReadsConnectInvalid`, `AConnectPressPendingKeepsTheHandUntilPromotion` (Hand stays after promotion), `ReconnectingRunsTheConnectCursorsAndRestoresOnRelease`. `DroppingAConnectionRestoresTheHoverCursor` and `CancellingAConnectionOverNothingRestoresIdle` may pass by accident (the cursor was never changed); `EscapeDuringAReconnectRestoresTheHoverCursor` passes already.

- [ ] **Step 3: Apply the connect cursors**

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Connection.cs`, at the end of `BeginConnection` (after `Invalidate();`) add:

```csharp
        ApplyCursor(Options.Cursors.ConnectFree, HostFor(node));
```

Replace the whole `UpdateConnection` method with:

```csharp
    private void UpdateConnection(int screenX, int screenY)
    {
        _connectionFreeEnd = ScreenToGraph(screenX, screenY);
        _connectionSnap = FindSnapTarget(_connectionFreeEnd);
        _connectionSnapIsValid = _connectionSnap is { } candidate && UserHookAccepts(candidate);
        if (_connectionSnap is { } snap)
            _connectionFreeEnd = HandlePosition(snap.Node, snap.Handle);

        ApplyCursor(ConnectionCursor, _connectionSnap is { } target ? HostFor(target.Node) : null);
        Invalidate();
    }

    /// <summary>What the pending line's free end is over, as a cursor: nothing, a target the drop will take, or one the consumer's hook refuses.</summary>
    private GraphCursor ConnectionCursor =>
        _connectionSnap is null ? Options.Cursors.ConnectFree
        : _connectionSnapIsValid ? Options.Cursors.ConnectValid
        : Options.Cursors.ConnectInvalid;
```

In `ResetConnectionState`, replace

```csharp
        _mode = InteractionMode.None;
        ReleaseMouseCapture();
        Invalidate();
```

with

```csharp
        _mode = InteractionMode.None;
        RestoreCursor();
        ReleaseMouseCapture();
        Invalidate();
```

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Reconnect.cs`, at the end of `BeginReconnect`, after `CaptureMouse();` add:

```csharp
        ApplyCursor(Options.Cursors.ConnectFree, HoveredHost);
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCursorTests|FullyQualifiedName~NodeGraphConnectionTests|FullyQualifiedName~NodeGraphReconnectTests|FullyQualifiedName~NodeGraphCenterConnectTests|FullyQualifiedName~NodeGraphConnectAffordancePaintTests|FullyQualifiedName~NodeGraphConnectZOrderTests|FullyQualifiedName~NodeGraphPerimeter"; dotnet build-server shutdown`
Expected: PASS.

- [ ] **Step 5: Format and commit**

```powershell
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Connection.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Reconnect.cs tests/Darkraise.Tests/Win32UI/NodeGraphCursorTests.cs
git commit -m "feat(nodegraph): connection cursors"
```

---

### Task 9: Waypoint and resize cursors (rows 28-29)

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Waypoints.cs:86-98` (`BeginWaypointDrag`) and `:142-152` (`ResetWaypointDrag`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Resize.cs:115-138` (`BeginResize`), `:149-220` (`UpdateResize` tail), `:259-274` (`CancelResize`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs:682-693` (`OnMouseUp` Resizing branch)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphCursorTests.cs`

**Interfaces:**
- Consumes: `ApplyCursor`, `RestoreCursor`, `HoveredHost` (Task 4); `ResizeCursorFor(GraphResizeHandle)` (Task 5); `Options.Cursors.Waypoint`; `_resizeHandle`, `_resizeNode`.
- Produces: nothing new.

- [ ] **Step 1: Write the failing tests**

Append inside the `NodeGraphCursorTests` class:

```csharp
    // ── Waypoints and resizing: rows 28-29 ──

    [Fact]
    public void DraggingAMidpointAppliesWaypointNotWaypointInsert()
    {
        var graph = EdgeGraph();
        graph.SelectEdge(graph.Edges["e"]!);
        graph.UpdateHover(200, 125);
        Assert.Equal(CursorType.Cross, graph.Cursor);

        graph.OnMouseDownForTests(MouseButton.Left, 200, 125);
        Assert.Equal(NodeGraph.InteractionMode.DraggingWaypoint, graph.CurrentModeForTests);
        Assert.Equal(CursorType.SizeAll, graph.Cursor);

        graph.OnMouseMove(200, 60);
        Assert.Equal(CursorType.SizeAll, graph.Cursor);

        // Released on the waypoint the drag inserted: the filled grip is what the pointer rests on.
        graph.OnMouseUp(MouseButton.Left, 200, 60);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        Assert.Single(graph.Edges["e"]!.Waypoints);
        Assert.Equal(CursorType.SizeAll, graph.Cursor);

        graph.UpdateHover(600, 500);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Fact]
    public void EscapeDuringAWaypointDragRestoresTheHoverCursor()
    {
        var graph = EdgeGraph();
        graph.SelectEdge(graph.Edges["e"]!);
        graph.OnMouseDownForTests(MouseButton.Left, 200, 125);
        graph.OnMouseMove(200, 60);

        graph.HandleKeyForTests(0x1B, shift: false);

        // The insert is undone and the pointer at (200,60) rests on nothing.
        Assert.Empty(graph.Edges["e"]!.Waypoints);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Theory]
    [InlineData(GraphResizeHandle.Top, CursorType.SizeNS)]
    [InlineData(GraphResizeHandle.TopLeft, CursorType.SizeNWSE)]
    [InlineData(GraphResizeHandle.BottomLeft, CursorType.SizeNESW)]
    public void ResizingAppliesTheGripsDirectionOnTheCanvasAndTheHost(GraphResizeHandle handle, CursorType expected)
    {
        var graph = ResizableNode();
        var node = graph.Nodes["a"]!;
        var grip = NodeGraph.ResizeHandlePosition(node, handle);

        graph.OnMouseDownForTests(MouseButton.Left, (int)grip.X, (int)grip.Y);
        Assert.Equal(NodeGraph.InteractionMode.Resizing, graph.CurrentModeForTests);
        Assert.Equal(expected, graph.Cursor);
        Assert.Equal(expected, HostOf(graph, "a").Cursor);

        graph.OnMouseMove((int)grip.X - 20, (int)grip.Y - 20);
        Assert.Equal(expected, graph.Cursor);
    }

    /// <summary>The grip follows the pointer, so after the release the pointer still rests on it and the hover resolution keeps its cursor.</summary>
    [Fact]
    public void ReleasingAResizeRestoresTheHoverCursorAtTheGrip()
    {
        var graph = ResizableNode();
        var node = graph.Nodes["a"]!;

        graph.OnMouseDownForTests(MouseButton.Left, 100, 100); // TopLeft
        graph.OnMouseMove(80, 80);
        graph.OnMouseUp(MouseButton.Left, 80, 80);

        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        Assert.Equal(80f, node.X, 3);
        Assert.Equal(CursorType.SizeNWSE, graph.Cursor);

        graph.UpdateHover(600, 500);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    /// <summary>Escape puts the node back, so the pointer at (150,90) is ten units above the restored top edge and rests on nothing.</summary>
    [Fact]
    public void EscapeDuringAResizeRestoresIdle()
    {
        var graph = ResizableNode();
        graph.OnMouseDownForTests(MouseButton.Left, 150, 100); // Top
        graph.OnMouseMove(150, 90);
        Assert.Equal(CursorType.SizeNS, graph.Cursor);

        graph.HandleKeyForTests(0x1B, shift: false);

        Assert.Equal(100f, graph.Nodes["a"]!.Y, 3);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
        Assert.Equal(CursorType.Arrow, HostOf(graph, "a").Cursor);
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCursorTests"; dotnet build-server shutdown`
Expected: FAIL — `DraggingAMidpointAppliesWaypointNotWaypointInsert` (Cross stays), all three `ResizingAppliesTheGripsDirectionOnTheCanvasAndTheHost` cases (the press leaves whatever hover set; no hover ran, so Arrow), `EscapeDuringAResizeRestoresIdle` (Arrow before Escape, so the first assertion on SizeNS fails). `ReleasingAResizeRestoresTheHoverCursorAtTheGrip` and `EscapeDuringAWaypointDragRestoresTheHoverCursor` may pass by accident.

- [ ] **Step 3: Apply and restore around both gestures**

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Waypoints.cs`, at the end of `BeginWaypointDrag`, after `CaptureMouse();` add:

```csharp
        ApplyCursor(Options.Cursors.Waypoint, HoveredHost);
```

In `ResetWaypointDrag`, replace

```csharp
        _mode = InteractionMode.None;
        ReleaseMouseCapture();
        Invalidate();
```

with

```csharp
        _mode = InteractionMode.None;
        RestoreCursor();
        ReleaseMouseCapture();
        Invalidate();
```

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Resize.cs`, at the end of `BeginResize`, after `CaptureMouse();` add:

```csharp
        ApplyCursor(ResizeCursorFor(handle), HostFor(node));
```

At the end of `UpdateResize`, after the `if (movesTop || movesBottom) _resizeNode.Height = bottom - top;` statement, add:

```csharp
        ApplyCursor(ResizeCursorFor(_resizeHandle), HostFor(_resizeNode));
```

In `CancelResize`, replace

```csharp
        _resizeNode = null;
        _mode = InteractionMode.None;
        ReleaseMouseCapture();
```

with

```csharp
        _resizeNode = null;
        _mode = InteractionMode.None;
        RestoreCursor();
        ReleaseMouseCapture();
```

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs`, in `OnMouseUp`, the Resizing branch:

```csharp
            _mode = InteractionMode.None;
            ReleaseMouseCapture();
            EndResize();
            return;
```

becomes

```csharp
            _mode = InteractionMode.None;
            RestoreCursor();
            ReleaseMouseCapture();
            EndResize();
            return;
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCursorTests|FullyQualifiedName~NodeGraphWaypointTests|FullyQualifiedName~NodeGraphResizeTests|FullyQualifiedName~NodeGraphGuides|FullyQualifiedName~NodeGraphAutoPan"; dotnet build-server shutdown`
Expected: PASS.

- [ ] **Step 5: Format and commit**

```powershell
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Waypoints.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Resize.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs tests/Darkraise.Tests/Win32UI/NodeGraphCursorTests.cs
git commit -m "feat(nodegraph): waypoint and resize cursors"
```

---

### Task 10: Annotation drag, resize and draw cursors (rows 30-33)

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.AnnotationEdit.cs:59-72` (`BeginAnnotationResize`), `:190-199` (`BeginAnnotationDrag`), `:234-240` (`ResetAnnotationGesture`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.AnnotationDraw.cs:42-48` (`BeginDrawAnnotation`), `:50-59` (`CancelDrawAnnotation`), `:61-70` (`BeginAnnotationDraw`), `:80-86` (`EndAnnotationDraw` head)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Cursors.cs` (`ResolveHoverCursor`: the draw-armed line)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Options.cs:84` (`_drawAnnotationArmed = false;` in the `Interactive` arm)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphCursorTests.cs`

**Interfaces:**
- Consumes: `ApplyCursor`, `RestoreCursor`, `HoveredHost` (Task 4); `AnnotationResizeCursorFor(GraphAnnotationHandle)` (Task 5); `Options.Cursors.AnnotationDrag` / `.Draw`; `_drawAnnotationArmed`.
- Produces: nothing new.

Row 32 says "Cross on canvas and every host". Hover tracking already writes the host under the pointer on every move (Task 4), so arming writes the canvas and the currently hovered host, and each other host receives `Draw` the moment the pointer reaches it through `UpdateHover` — visually identical to writing every host up front, with no second bookkeeping path to keep in step with `_cursorHost` (see Deviations).

- [ ] **Step 1: Write the failing tests**

Append inside the `NodeGraphCursorTests` class:

```csharp
    // ── Annotations: rows 30-33 ──

    [Fact]
    public void DraggingASelectedAnnotationAppliesAnnotationDragAndRestoresIdleOnRelease()
    {
        var (graph, _) = NodeGraphAnnotationGestureTests.Selected();
        graph.UpdateHover(250, 200); // interior: not a border, so Idle at rest
        Assert.Equal(CursorType.Arrow, graph.Cursor);

        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        Assert.Equal(NodeGraph.InteractionMode.AnnotationPressPending, graph.CurrentModeForTests);
        Assert.Equal(CursorType.Arrow, graph.Cursor);

        graph.OnMouseMoveForTests(270, 230);
        Assert.Equal(NodeGraph.InteractionMode.DraggingAnnotation, graph.CurrentModeForTests);
        Assert.Equal(CursorType.SizeAll, graph.Cursor);

        graph.OnMouseUpForTests(MouseButton.Left, 270, 230);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Fact]
    public void EscapeDuringAnAnnotationDragRestoresTheHoverCursor()
    {
        var (graph, annotation) = NodeGraphAnnotationGestureTests.Selected();
        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        graph.OnMouseMoveForTests(300, 260);
        Assert.Equal(CursorType.SizeAll, graph.Cursor);

        graph.HandleKeyForTests(0x1B, shift: false);

        Assert.Equal(100f, annotation.X, 3);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Theory]
    [InlineData(GraphAnnotationHandle.TopLeft, CursorType.SizeNWSE)]
    [InlineData(GraphAnnotationHandle.TopRight, CursorType.SizeNESW)]
    public void ResizingAnAnnotationAppliesTheCornersDirection(GraphAnnotationHandle handle, CursorType expected)
    {
        var (graph, annotation) = NodeGraphAnnotationGestureTests.Selected();
        var corner = NodeGraph.AnnotationHandlePosition(annotation, handle);

        graph.OnMouseDownForTests(MouseButton.Left, (int)corner.X, (int)corner.Y);
        Assert.Equal(NodeGraph.InteractionMode.ResizingAnnotation, graph.CurrentModeForTests);
        Assert.Equal(expected, graph.Cursor);

        graph.OnMouseMoveForTests((int)corner.X, (int)corner.Y - 20);
        Assert.Equal(expected, graph.Cursor);
    }

    /// <summary>Escape restores the bounds; the pointer at (90,90) is then fourteen units from the corner and two outside the border band, so it rests on nothing.</summary>
    [Fact]
    public void EscapeDuringAnAnnotationResizeRestoresIdle()
    {
        var (graph, annotation) = NodeGraphAnnotationGestureTests.Selected();
        graph.OnMouseDownForTests(MouseButton.Left, 100, 100);
        graph.OnMouseMoveForTests(90, 90);
        Assert.Equal(CursorType.SizeNWSE, graph.Cursor);

        graph.HandleKeyForTests(0x1B, shift: false);

        Assert.Equal(new GraphBounds(100f, 100f, 300f, 200f), annotation.Bounds);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Fact]
    public void ArmingADrawAppliesDrawToTheCanvasAndTheHoveredHost()
    {
        var graph = NodeGraphDragModeTests.Canvas();
        graph.UpdateHover(120, 110); // over node "a"

        graph.BeginDrawAnnotation();

        Assert.Equal(CursorType.Cross, graph.Cursor);
        Assert.Equal(CursorType.Cross, HostOf(graph, "a").Cursor);
    }

    [Fact]
    public void WhileArmedEveryHostThePointerReachesReadsDraw()
    {
        var graph = NodeGraphDragModeTests.Canvas();
        graph.Nodes.Add(new GraphNode { Id = "b", X = 300f, Y = 300f, Width = 80f, Height = 40f });
        graph.UpdateHover(500, 400);
        graph.BeginDrawAnnotation();

        graph.UpdateHover(120, 110);
        Assert.Equal(CursorType.Cross, HostOf(graph, "a").Cursor);

        graph.UpdateHover(320, 310);
        Assert.Equal(CursorType.Cross, HostOf(graph, "b").Cursor);
        Assert.Equal(CursorType.Arrow, HostOf(graph, "a").Cursor);
    }

    [Fact]
    public void DrawingKeepsDrawAndTheReleaseRestoresIdle()
    {
        var graph = NodeGraphDragModeTests.Canvas();
        graph.UpdateHover(500, 400);
        graph.BeginDrawAnnotation();

        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);
        Assert.Equal(NodeGraph.InteractionMode.DrawingAnnotation, graph.CurrentModeForTests);
        Assert.Equal(CursorType.Cross, graph.Cursor);

        graph.OnMouseMoveForTests(300, 250);
        Assert.Equal(CursorType.Cross, graph.Cursor);

        graph.OnMouseUpForTests(MouseButton.Left, 300, 250);
        Assert.False(graph.IsDrawAnnotationArmed);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Fact]
    public void CancellingAnArmedDrawRestoresTheHoverCursor()
    {
        var graph = NodeGraphDragModeTests.Canvas();
        graph.UpdateHover(500, 400);
        graph.BeginDrawAnnotation();
        Assert.Equal(CursorType.Cross, graph.Cursor);

        graph.CancelDrawAnnotation();

        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Fact]
    public void EscapeWhileArmedRestoresTheHoverCursor()
    {
        var graph = NodeGraphDragModeTests.Canvas();
        graph.UpdateHover(500, 400);
        graph.BeginDrawAnnotation();

        graph.HandleKeyForTests(0x1B, shift: false);

        Assert.False(graph.IsDrawAnnotationArmed);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }

    [Fact]
    public void LockingTheGraphWhileArmedRestoresIdle()
    {
        var graph = NodeGraphDragModeTests.Canvas();
        graph.UpdateHover(500, 400);
        graph.BeginDrawAnnotation();

        graph.Options.Interaction.Interactive = false;

        Assert.False(graph.IsDrawAnnotationArmed);
        Assert.Equal(CursorType.Arrow, graph.Cursor);
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCursorTests"; dotnet build-server shutdown`
Expected: FAIL — `DraggingASelectedAnnotationAppliesAnnotationDragAndRestoresIdleOnRelease` (never SizeAll), `EscapeDuringAnAnnotationDragRestoresTheHoverCursor`, both `ResizingAnAnnotationAppliesTheCornersDirection` cases, `EscapeDuringAnAnnotationResizeRestoresIdle`, `ArmingADrawAppliesDrawToTheCanvasAndTheHoveredHost`, `WhileArmedEveryHostThePointerReachesReadsDraw`, `DrawingKeepsDrawAndTheReleaseRestoresIdle`, `CancellingAnArmedDrawRestoresTheHoverCursor`, `EscapeWhileArmedRestoresTheHoverCursor`, `LockingTheGraphWhileArmedRestoresIdle` (all: Cross never appears).

- [ ] **Step 3: Apply and restore around the annotation gestures**

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.AnnotationEdit.cs`, at the end of `BeginAnnotationResize`, after `CaptureMouse();` add:

```csharp
        ApplyCursor(AnnotationResizeCursorFor(handle), null);
```

At the end of `BeginAnnotationDrag`, after `_mode = InteractionMode.DraggingAnnotation;` add (the press already holds the capture, so the refresh fires):

```csharp
        ApplyCursor(Options.Cursors.AnnotationDrag, null);
```

Replace the whole `ResetAnnotationGesture` with:

```csharp
    private void ResetAnnotationGesture()
    {
        _annotation = null;
        _mode = InteractionMode.None;
        RestoreCursor();
        ReleaseMouseCapture();
        Invalidate();
    }
```

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.AnnotationDraw.cs`, replace `BeginDrawAnnotation`, `CancelDrawAnnotation` and `BeginAnnotationDraw` with:

```csharp
    public void BeginDrawAnnotation()
    {
        if (!Options.Interaction.Interactive)
            return;
        CancelActiveGesture();
        _drawAnnotationArmed = true;

        // The hovered host now; every other host picks the cursor up from hover as the pointer
        // reaches it, the same way it would for any other at-rest cursor.
        ApplyCursor(Options.Cursors.Draw, HoveredHost);
    }

    public void CancelDrawAnnotation()
    {
        _drawAnnotationArmed = false;
        bool drawing = _mode == InteractionMode.DrawingAnnotation;
        if (drawing)
            _mode = InteractionMode.None;

        RestoreCursor();

        if (drawing)
        {
            ReleaseMouseCapture();
            Invalidate();
        }
    }

    private void BeginAnnotationDraw(int screenX, int screenY)
    {
        _drawAnnotationArmed = false;
        _drawMoved = false;
        _pressX = _drawCurrentX = screenX;
        _pressY = _drawCurrentY = screenY;
        _gestureButton = MouseButton.Left;
        _mode = InteractionMode.DrawingAnnotation;
        CaptureMouse();
        ApplyCursor(Options.Cursors.Draw, HoveredHost);
    }
```

In `EndAnnotationDraw`, replace

```csharp
        _mode = InteractionMode.None;
        ReleaseMouseCapture();
        Invalidate();
```

with

```csharp
        _mode = InteractionMode.None;
        RestoreCursor();
        ReleaseMouseCapture();
        Invalidate();
```

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Cursors.cs`, in `ResolveHoverCursor`, directly after the `if (!Options.Interaction.Interactive) return cursors.Idle;` statement, insert:

```csharp
        if (_drawAnnotationArmed)
            return cursors.Draw;
```

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Options.cs`, in the `Interactive` arm of `OnOptionChanged`, replace the line

```csharp
                    _drawAnnotationArmed = false;
```

with

```csharp
                    CancelDrawAnnotation();
```

(`CancelActiveGesture()` on the line above has already ended a live draw, so this call only disarms and restores the cursor.)

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCursorTests|FullyQualifiedName~NodeGraphAnnotation|FullyQualifiedName~GraphOptionsWiringTests|FullyQualifiedName~NodeGraphKeyboard|FullyQualifiedName~NodeGraphInteractive"; dotnet build-server shutdown`
Expected: PASS. `GraphOptionsWiringTests.AssigningOptionsRebindsNotifications` still sees `IsDrawAnnotationArmed` go false on lock.

- [ ] **Step 5: Format and commit**

```powershell
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.AnnotationEdit.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.AnnotationDraw.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Cursors.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Options.cs tests/Darkraise.Tests/Win32UI/NodeGraphCursorTests.cs
git commit -m "feat(nodegraph): annotation gesture cursors"
```

---

### Task 11: Whole-solution build and full suite

**Files:**
- No source changes expected. Test: the whole `tests/Darkraise.Tests` project.

**Interfaces:**
- Consumes: Tasks 1-10.
- Produces: a green framework suite on `feat/nodegraph-cursors`.

- [ ] **Step 1: Build the whole solution**

Run: `dotnet build "Darkraise Framework.slnx"; dotnet build-server shutdown`
Expected: `0 Error(s)`. A DRUI020 error means a numeric literal landed in a flagged position — move it to a `[ThemeExempt]` constant rather than suppressing the rule. A nullable warning on `_resizeNode` in `UpdateResize`'s new `ApplyCursor` line cannot occur: the method returns early when `_resizeNode is null`.

- [ ] **Step 2: Run the full test suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj; dotnet build-server shutdown`
Expected: every test passes. If a test outside the classes named above fails, it is pinning either the cursor over an edge (now `Hand`, row 7), the cursor on a locked graph over an affordance (now `Arrow`, row 36), or a `HoverChanged` count that assumed the cursor and the hover changed together; read the assertion, confirm it pinned behaviour this spec changes, and update the expectation in the same commit as a one-line reason.

- [ ] **Step 3: Confirm nothing is left running and report**

Run: `Get-Process -Name dotnet,VBCSCompiler,MSBuild -ErrorAction SilentlyContinue | Select-Object Id,ProcessName,StartTime`
Expected: no processes started by this session remain (the shutdown calls above end the compiler servers; kill by PID only what you started). Then report the branch name and the ten commits; do not merge or push.

---

## Deviations from the spec

Each of these is a place where the spec's verified state or design did not match the code on 2026-09-02, or where the spec left a choice open; the coordinator can turn them into errata.

1. **File paths.** `Window.cs`, `Control.cs` and `InputRouter.cs` live at `src/Darkraise.Win32UI/Controls/Window.cs`, `src/Darkraise.Win32UI/Controls/Control.cs` and `src/Darkraise.Win32UI/Core/InputRouter.cs`. The spec's line numbers are right (`WM_SETCURSOR` 1269-1292, `ResolveCursorTarget` 1639-1651, `MapCursorId` 1670-1684, `Cursor`/`CustomCursor` 694-697, `HandleSetCursor` 1190-1210, `SetCapture` 99 and 238).
2. **No native `SetCursor` recording shim exists.** `NativeMethods.SetCursor` is a bare `LibraryImport`; `Popover`, `MenuPopup` and `NotificationBanner` call it directly with no seam, and `WindowCursorTests` today tests only the pure `ResolveSetCursorId`. Task 2 adds `Window.SetCursorForTest` (an `Action<IntPtr>` that replaces the native call) and routes both the `WM_SETCURSOR` path and `RefreshCursor` through one private `SetCursorHandle`.
3. **`RefreshCursor` must load Arrow itself.** `ResolveCursorTarget` returns "defer to the OS" for `Arrow`; under capture nothing runs after the refresh, so Task 2 loads `IDC_ARROW` explicitly. The `WM_SETCURSOR` path keeps deferring.
4. **`EdgeDrag` and `LabelEdit` slots are not created.** No mapping row consumes `EdgeDrag` and there is no edge-drag gesture. Row 35 declares the label editor's cursor TextBox-owned, and `TextBox` rewrites `Cursor = IBeam` on two internal paths (`TextBox.cs:1109`, `:1233`), so a `LabelEdit` slot could not be honoured reliably. 22 slots remain.
5. **Row 17 (minimap) is not decided in `OverlayChildAt`.** `GraphMinimap` is a hit-test-visible control with its own `OnMouseDown`/`OnMouseMove` (`GraphMinimap.cs:153-166`) that never forwards moves to the canvas, so `UpdateHover` never runs over it and `WM_SETCURSOR` reads the minimap's own `Cursor`. Task 6 writes the `Minimap` slot onto the minimap control at construction, on a slot write, and on `Options` replacement (via `ReconciledOptions`). Other overlay children resolved by `OverlayChildAt` (a toolbar's reach strip) read `Idle`.
6. **`PressCanvas` and `PressHost` test the grips in different orders.** Canvas: reconnect → waypoint → handle → resize → edge. Host: reconnect → handle → resize → waypoint → connect affordance. The spec asks for "the same order PressCanvas/PressHost test them"; the hover resolution follows the canvas order. The two differ only when a waypoint grip coincides with a port or a resize grip inside a host's bounds, where the press would connect or resize but the cursor says waypoint.
7. **Row 32 "Cross on canvas and every host".** Task 10 writes the canvas and the hovered host at arming time and lets `UpdateHover` — which now applies the cursor on every move — carry `Draw` to each host as the pointer reaches it. Visually the same; there is no second list of hosts to keep in step with `_cursorHost`.
8. **The cursor is applied on every hover move, not only on a hover change.** `UpdateHover`'s change detection compares the hovered overlay child, node, edge, handle and connect node; the new grips (resize corner, midpoint, annotation band) are not hover objects, so a move from a grip onto the body it sits on changes nothing `HoverChanged` reports. Task 4 therefore writes the cursor before the change check. `HoverChanged` cardinality and hover painting are unchanged, as the spec requires.
9. **Restores re-resolve at the pointer's last position rather than reusing the frozen hover fields.** The hover fields stop updating when a gesture starts, so "back to the hover resolution" from those fields would restore the cursor for where the pointer was at press time (a Hand from the port the connection started at). `RestoreCursor()` runs the geometry resolution at `_lastPointerX/_lastPointerY`, which `UpdateHover` now records too so a click without a move restores for the rest position. After a resize or waypoint drag the grip has followed the pointer, so the restored cursor is the grip's — the tests in Tasks 9 pin this.
10. **Restores run before `ReleaseMouseCapture()`.** `RefreshCursor` is a no-op without capture, and `WM_SETCURSOR` only returns with the next mouse message, so a restore after the release would leave the gesture cursor on screen until the pointer moved. Every teardown therefore calls `RestoreCursor()` on the line before its release; where the release lives in `OnMouseUp` (node drag, resize, marquee) the restore is added there.
11. **The connect-press-pending row (23) needs no code.** The press lands on an affordance the hover already painted `Port` (Hand) for, and promotion goes straight into `UpdateConnection`, which applies the connect cursor on that same move.
12. **Locking the graph disarms a draw through `CancelDrawAnnotation()`** instead of writing `_drawAnnotationArmed = false` directly (`NodeGraph.Options.cs:84`), so the `Draw` cursor is restored with the disarm.
13. **Row 14 covers the border and caption bands only.** The interior of a selected annotation, where a press arms a move, reads `Idle` at rest exactly as the row states; Task 10's first test pins Arrow there before the drag begins. If the owner wants `Annotation` over a selected interior too, `SelectedAnnotationBodyAt` would go after `AnnotationAt` in `ResolveHoverCursor`.

## Self-review

**Spec coverage, row by row.** 1 `Idle` → Task 4 (`BlankCanvasReadsIdle`). 2 `NodeHover` → Task 4. 3 port → Task 4 (`APortReadsPortOnTheCanvasAndTheHost`, plus the existing `APortShowsTheHandCursor`). 4 centre disc → Task 4's `targets.Connect` arm (existing `TheCentreDiscShowsTheHandCursor`). 5 perimeter band → Task 4 (`ThePerimeterBandReadsPort`). 6 perimeter compass grip → Task 4's `targets.Handle` arm (reached through `HandleAt` → `ActiveGrips`; no dedicated test, same branch as row 3). 7 edge → Task 4. 8 reconnect grip → Task 5. 9 filled waypoint → Task 5. 10 midpoint → Task 5. 11-13 resize grips → Task 5. 14 annotation band → Task 5. 15 annotation corner → Task 5. 16 overlay buttons → unchanged, `Button` sets `Cursor = Hand` (`Button.cs:12`). 17 minimap → Task 6. 18 press pending → unchanged (Task 7 test `APendingPressLeavesTheHoverCursorAlone`). 19 node drag → Task 7. 20 attach candidate → same as 19, no state to key on (spec "Out of scope"). 21 pan, every button and mode → Task 7. 22 marquee → Task 7. 23 connect press pending → unchanged until promotion (Task 8 test). 24-26 connect free/valid/invalid → Task 8. 27 reconnect → Task 8. 28 waypoint drag and midpoint insert → Task 9. 29 resize by grip → Task 9. 30 annotation drag → Task 10. 31 annotation resize by corner → Task 10. 32 draw armed → Task 10. 33 drawing → Task 10. 34 auto-pan → unchanged, the gesture's cursor stays applied under capture and `UpdateConnection`/`UpdateResize` re-apply on each tick that calls them. 35 label edit → unchanged, `TextBox` owns IBeam. 36 locked graph → Task 4 (at rest) and Task 7 (`ALockedGraphPansWithPanAndRestsWithIdle`). Escape and every gesture end restore → Tasks 7-10 (`RestoreCursor` before every `ReleaseMouseCapture`), `ClearHover`/`PruneHover` → Task 4. `CursorMappingTests` extension → Task 3. `WindowCursorTests` extension → Task 2. `NodeGraphCursorTests` → Tasks 4-10. Existing `NodeGraphConnectAffordancePaintTests` 282-326 → run unchanged in Tasks 4, 5 and 8.

**Placeholder scan.** Every code step carries its code; no "similar to", "TBD" or "add handling" steps. Every method referenced exists in the repo (`ReconnectTargetAt`, `WaypointGripAt`, `ResizeHandleAt`, `AnnotationHandleAt`, `AnnotationAt`, `HandleAt`, `EdgeAt`, `NodeAt`, `OverlayChildAt`, `ConnectAffordanceAt`, `HostFor`, `HandlePosition`, `ResizeHandlePosition`, `AnnotationHandlePosition`, `ResolveCursorTarget`, `ResolveSetCursorId`, `SetInputRouterForTest`, `IsCapturedBy`) or is defined in a task (`GraphCursor`, `GraphCursorOptions`, `GraphOptions.Cursors`, `InputRouter.CapturedControl`, `Window.RefreshCursor`, `Window.StockCursorHandle`, `Window.SetCursorForTest`, `Control.ResolveClientCursorHandle`, `HoverTargets`, `ResolveHoverTargets`, `ApplyCursor`, `ApplyHoverCursor`, `RestoreCursor`, `ResolveHoverCursor`, `HoveredHost`, `ResizeCursorFor`, `AnnotationResizeCursorFor`, `ConnectionCursor`).

**Type consistency.** `ApplyCursor(GraphCursor, GraphNodeHost?)` is defined in Task 4 and called with that shape in Tasks 4-10. `RestoreCursor()` takes no arguments everywhere. `ResizeCursorFor(GraphResizeHandle)` / `AnnotationResizeCursorFor(GraphAnnotationHandle)` (Task 5) are the names Tasks 9 and 10 call. `Window.StockCursorHandle(int)` (Task 2) is used by Task 3's `ResolveClientCursorHandle` and by the tests in Tasks 2 and 3. `Window.SetCursorForTest` is an `Action<IntPtr>?` property in Task 2 and assigned `applied.Add` in the tests. Test fixtures `EdgeGraph`, `BlankCanvas`, `ResizableNode`, `HostOf`, `Port`, `Hover`, `SolidBgra` are defined once in Task 4's file and reused by Tasks 5-10 in the same class.
