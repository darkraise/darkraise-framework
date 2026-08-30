# NodeGraph Spec 5, Phase 1 — Options Spine Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

> **Implementer assignments:** each task names its implementer agent in an
> `**Implementer:**` line. When executing with
> superpowers:subagent-driven-development, REQUIRED SUB-SKILL:
> dcc-superpower-companions:dispatching-tiered-implementers. Under
> superpowers:executing-plans these lines are inert; ignore them.

**Goal:** Move all twenty-two of `NodeGraph`'s public configuration properties behind a grouped `GraphOptions` object, with behaviour-preserving forwarders and preset factory scaffolding, so phases 2–4 have a spine to hang new options on.

**Architecture:** Five option group classes hold the state. `NodeGraph` keeps every existing property as a forwarder reading and writing the group's field — never a parallel copy — so there is exactly one source of truth. Each group raises a `Changed(propertyName)` notification that `NodeGraph` maps to the *same* side effect the old setter had, including "no side effect" for the properties that were inert. That is what makes this phase behaviour-preserving rather than merely source-compatible.

**Tech Stack:** C# / .NET 10, `Darkraise.Win32UI`, xUnit (`tests/Darkraise.Tests`).

**Spec:** `docs/superpowers/specs/2026-08-30-win32ui-nodegraph-spec5-configurable-graph-design.md`

## Global Constraints

- **No behaviour change.** Phase 1 changes where configuration state lives, nothing else. Every property keeps its current default, its current validation, and its current invalidation side effect.
- **No new invalidations.** Properties that are inert auto-properties today (`AutoPan`, `SnapToGrid`, `SnapGrid`, `FitViewOnLoad`, `AlignmentGuides`, `CanvasDragMode`, `IsValidConnection`, `CanvasContextMenu`) must stay inert. The suite pins invalidation counters (`NodeMovedCountForTests`, `HandlePaintCountForTests`); a spurious repaint fails them and is a real regression.
- **Forwarders share the group's backing field.** Never a parallel copy. This is the rule that makes the two spellings incapable of drifting.
- **`[Obsolete]` is added last** (Task 7), after framework-internal readers are migrated, so the build never passes through a CS0618 warning storm.
- **Only the twenty-two existing properties** move in this phase. New options (`ConnectMode`, `CenterGripRadius`, `PerimeterHoverBand`, `Chrome`, `Padding`, `MinSize`, `LabelInFootprint`) arrive with the features that need them, in phases 2–3. Creating them here would leave dead options nothing reads.
- **The twenty-two:** `AutoPan`, `AlignmentGuides`, `CanvasDragMode`, `IsValidConnection`, `CanvasContextMenu`, `Interactive`, `SnapToGrid`, `SnapGrid`, `FitViewOnLoad`, `DetailFloor`, `MinZoom`, `MaxZoom`, `ConnectionLineRouting`, `SpreadStepEdges`, `RouteAroundObstacles`, `BundleFanIn`, `CorridorMargin`, `HandleVisibility`, `ShowMinimap`, `ShowZoomControls`, `Background`, `BackgroundGap`.
- **Test command:** `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "<filter>"` from the framework repo root.
- **Known pre-existing failures** under full-suite load, which pass in isolation and are not yours: `StressLayoutTimingTests.CorpusSizedComponentLaysOutWithinBudget`, `NodeGraphRoutingTimingTests.LargeGraphRoutesWithinBudget`, three `CalendarRangeFocusTests`, `ClipboardTests.SetHtml`.

---

### Task 1: The option group classes

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphOptionsGroup.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphInteractionOptions.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphViewportOptions.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphEdgeOptions.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphNodeOptions.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphChromeOptions.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphOptions.cs`
- Test: `tests/Darkraise.Tests/Win32UI/GraphOptionsTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `GraphOptions` with `Interaction`, `Viewport`, `Edges`, `Nodes`, `Chrome` properties; `GraphOptionsGroup` with `internal Action<string>? Changed` and `protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)`. Every group property's name matches the `NodeGraph` property it will back, except `GraphEdgeOptions.Routing`, which backs `ConnectionLineRouting`.

**Implementer:** dcc-superpower-companions:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1
**Approach:** inline - skip 3: the spec chose the grouped-object shape and the group membership

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/GraphOptionsTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class GraphOptionsTests
{
    [Fact]
    public void Defaults_MatchTheControlsHistoricalValues()
    {
        var options = new GraphOptions();

        Assert.True(options.Interaction.AutoPan);
        Assert.True(options.Interaction.AlignmentGuides);
        Assert.Equal(CanvasDragMode.Marquee, options.Interaction.CanvasDragMode);
        Assert.True(options.Interaction.Interactive);
        Assert.False(options.Viewport.SnapToGrid);
        Assert.Equal(new Size(15, 15), options.Viewport.SnapGrid);
        Assert.False(options.Viewport.FitViewOnLoad);
        Assert.Equal(20f, options.Viewport.DetailFloor);
        Assert.Equal(0.25f, options.Viewport.MinZoom);
        Assert.Equal(4f, options.Viewport.MaxZoom);
        Assert.Equal(GraphEdgeRouting.Bezier, options.Edges.Routing);
        Assert.Equal(GraphHandleVisibility.OnHover, options.Nodes.HandleVisibility);
        Assert.Equal(GraphBackground.None, options.Chrome.Background);
    }

    [Fact]
    public void ValidationLivesOnTheGroupNotTheForwarder()
    {
        var options = new GraphOptions();

        Assert.Throws<ArgumentOutOfRangeException>(() => options.Viewport.DetailFloor = -1f);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.Edges.CorridorMargin = float.NaN);

        options.Edges.CorridorMargin = 0.1f;
        Assert.Equal(0.5f, options.Edges.CorridorMargin);
    }

    [Fact]
    public void SettingAPropertyRaisesChangedWithItsName()
    {
        var options = new GraphOptions();
        var seen = new List<string>();
        options.Nodes.Changed = seen.Add;

        options.Nodes.HandleVisibility = GraphHandleVisibility.Always;

        Assert.Equal(["HandleVisibility"], seen);
    }

    [Fact]
    public void SettingAPropertyToItsCurrentValueRaisesNothing()
    {
        var options = new GraphOptions();
        var seen = new List<string>();
        options.Nodes.Changed = seen.Add;

        options.Nodes.HandleVisibility = options.Nodes.HandleVisibility;

        Assert.Empty(seen);
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~GraphOptionsTests"`
Expected: FAIL — build error, `GraphOptions` does not exist.

- [ ] **Step 3: Write the group base**

Create `Options/GraphOptionsGroup.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using System.Runtime.CompilerServices;

/// <summary>
/// Shared change notification for the <see cref="GraphOptions"/> groups. The name of the property
/// that changed travels with the notification because the control maps each one to the side effect
/// its old setter had — and for several properties that side effect is deliberately nothing.
/// A group that simply announced "something changed" could not preserve that distinction.
/// </summary>
public abstract class GraphOptionsGroup
{
    internal Action<string>? Changed { get; set; }

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;

        field = value;
        Changed?.Invoke(name!);
    }
}
```

- [ ] **Step 4: Write the five groups**

Create `Options/GraphInteractionOptions.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>How the pointer behaves on the canvas.</summary>
public sealed class GraphInteractionOptions : GraphOptionsGroup
{
    private bool _autoPan = true;
    private bool _alignmentGuides = true;
    private CanvasDragMode _canvasDragMode = CanvasDragMode.Marquee;
    private bool _interactive = true;
    private Func<GraphConnection, bool>? _isValidConnection;
    private Func<GraphContextEventArgs, ContextMenu?>? _canvasContextMenu;

    /// <summary>Scroll the viewport while a pointer gesture sits near the canvas edge.</summary>
    public bool AutoPan { get => _autoPan; set => Set(ref _autoPan, value); }

    public bool AlignmentGuides { get => _alignmentGuides; set => Set(ref _alignmentGuides, value); }

    public CanvasDragMode CanvasDragMode { get => _canvasDragMode; set => Set(ref _canvasDragMode, value); }

    public bool Interactive { get => _interactive; set => Set(ref _interactive, value); }

    /// <summary>Final say on whether a proposed link may be created. Runs after structural checks.</summary>
    public Func<GraphConnection, bool>? IsValidConnection { get => _isValidConnection; set => Set(ref _isValidConnection, value); }

    public Func<GraphContextEventArgs, ContextMenu?>? CanvasContextMenu { get => _canvasContextMenu; set => Set(ref _canvasContextMenu, value); }
}
```

Create `Options/GraphViewportOptions.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;

/// <summary>Camera, grid and zoom bounds.</summary>
public sealed class GraphViewportOptions : GraphOptionsGroup
{
    private bool _snapToGrid;
    private Size _snapGrid = new(15, 15);
    private bool _fitViewOnLoad;
    private float _detailFloor = 20f;
    private float _minZoom = 0.25f;
    private float _maxZoom = 4f;

    public bool SnapToGrid { get => _snapToGrid; set => Set(ref _snapToGrid, value); }

    public Size SnapGrid { get => _snapGrid; set => Set(ref _snapGrid, value); }

    public bool FitViewOnLoad { get => _fitViewOnLoad; set => Set(ref _fitViewOnLoad, value); }

    /// <summary>
    /// Validation lives here, not on the control's forwarder: a consumer writing this group
    /// directly must be held to the same contract as one writing the old property.
    /// </summary>
    public float DetailFloor
    {
        get => _detailFloor;
        set
        {
            if (!float.IsFinite(value) || value < 0f)
                throw new ArgumentOutOfRangeException(nameof(value), value, "The detail floor must be finite and not negative.");
            Set(ref _detailFloor, value);
        }
    }

    /// <summary>
    /// Zoom bounds are validated as a pair by the control, which re-clamps the viewport when either
    /// moves. Setting one directly here stores it; the control's <c>SetZoomRange</c> is what
    /// enforces the pairing, and preset factories set both together.
    /// </summary>
    public float MinZoom { get => _minZoom; set => Set(ref _minZoom, value); }

    public float MaxZoom { get => _maxZoom; set => Set(ref _maxZoom, value); }
}
```

Create `Options/GraphEdgeOptions.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>Graph-wide edge defaults and routing behaviour.</summary>
public sealed class GraphEdgeOptions : GraphOptionsGroup
{
    private GraphEdgeRouting _routing = GraphEdgeRouting.Bezier;
    private bool _spreadStepEdges;
    private bool _routeAroundObstacles;
    private bool _bundleFanIn;
    private float _corridorMargin = 6f; // NodeGraph.DefaultCorridorMargin, which is private to the control

    /// <summary>Backs the control's <c>ConnectionLineRouting</c>, renamed.</summary>
    public GraphEdgeRouting Routing { get => _routing; set => Set(ref _routing, value); }

    public bool SpreadStepEdges { get => _spreadStepEdges; set => Set(ref _spreadStepEdges, value); }

    public bool RouteAroundObstacles { get => _routeAroundObstacles; set => Set(ref _routeAroundObstacles, value); }

    public bool BundleFanIn { get => _bundleFanIn; set => Set(ref _bundleFanIn, value); }

    /// <summary>
    /// Validation and the half-unit floor live here, not on the control's forwarder, so a direct
    /// group write is held to the same contract. Note the stored value can differ from the
    /// assigned one: the clamp is part of the contract, not a guard around it.
    /// </summary>
    public float CorridorMargin
    {
        get => _corridorMargin;
        set
        {
            if (!float.IsFinite(value))
                throw new ArgumentOutOfRangeException(nameof(value), $"CorridorMargin must be finite, not {value}.");
            Set(ref _corridorMargin, MathF.Max(0.5f, value));
        }
    }
}
```

Create `Options/GraphNodeOptions.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>Graph-wide node defaults. Phases 2-3 add Chrome, Padding, MinSize and LabelInFootprint.</summary>
public sealed class GraphNodeOptions : GraphOptionsGroup
{
    private GraphHandleVisibility _handleVisibility;

    public GraphHandleVisibility HandleVisibility { get => _handleVisibility; set => Set(ref _handleVisibility, value); }
}
```

Create `Options/GraphChromeOptions.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>Canvas furniture: backdrop, minimap and zoom controls.</summary>
public sealed class GraphChromeOptions : GraphOptionsGroup
{
    private bool _showMinimap;
    private bool _showZoomControls;
    private GraphBackground _background;
    private float? _backgroundGap;

    public bool ShowMinimap { get => _showMinimap; set => Set(ref _showMinimap, value); }

    public bool ShowZoomControls { get => _showZoomControls; set => Set(ref _showZoomControls, value); }

    public GraphBackground Background { get => _background; set => Set(ref _background, value); }

    /// <summary>Pattern spacing in graph units. Null tracks the snap grid.</summary>
    public float? BackgroundGap { get => _backgroundGap; set => Set(ref _backgroundGap, value); }
}
```

- [ ] **Step 5: Write the root**

Create `Options/GraphOptions.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Every knob a consumer turns to decide what kind of diagram tool a <see cref="NodeGraph"/>
/// behaves like, grouped by concern. Presets are factories returning a populated instance —
/// inspect one, assign it, then override what you like.
/// </summary>
public sealed partial class GraphOptions
{
    public GraphInteractionOptions Interaction { get; } = new();

    public GraphViewportOptions Viewport { get; } = new();

    public GraphEdgeOptions Edges { get; } = new();

    public GraphNodeOptions Nodes { get; } = new();

    public GraphChromeOptions Chrome { get; } = new();

    /// <summary>Routes every group's notification to one handler, which the control installs.</summary>
    internal void Subscribe(Action<string> changed)
    {
        Interaction.Changed = changed;
        Viewport.Changed = changed;
        Edges.Changed = changed;
        Nodes.Changed = changed;
        Chrome.Changed = changed;
    }
}
```

- [ ] **Step 6: Run tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~GraphOptionsTests"`
Expected: PASS, 3 tests.

- [ ] **Step 7: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/Options tests/Darkraise.Tests/Win32UI/GraphOptionsTests.cs
git commit -m "feat(nodegraph): add the graph options groups"
```

---

### Task 2: Mount Options on the control and route notifications

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Options.cs`
- Test: `tests/Darkraise.Tests/Win32UI/GraphOptionsWiringTests.cs`

**Interfaces:**
- Consumes: `GraphOptions`, `GraphOptions.Subscribe(Action<string>)` from Task 1.
- Produces: `NodeGraph.Options` (get/set, never null) and `private void OnOptionChanged(string name)`. Tasks 3–6 add `case` arms to `OnOptionChanged`; the switch's `default` arm is what keeps a migrated-but-inert property inert.

**Implementer:** dcc-superpower-companions:impl-opus-low
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4
**Approach:** inline - skip 3: the spec chose the mounted-object shape and the notification mapping

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/GraphOptionsWiringTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class GraphOptionsWiringTests
{
    public GraphOptionsWiringTests() => ThemeManager.Initialize();

    private static NodeGraph Canvas(int w = 800, int h = 600)
    {
        var graph = new NodeGraph { Width = w, Height = h, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, w, h));
        return graph;
    }

    [Fact]
    public void OptionsIsNeverNull()
    {
        Assert.NotNull(Canvas().Options);
    }

    [Fact]
    public void AssigningOptionsRebindsNotifications()
    {
        var graph = Canvas();
        var replacement = new GraphOptions();

        graph.Options = replacement;
        replacement.Nodes.HandleVisibility = GraphHandleVisibility.Always;

        Assert.Same(replacement, graph.Options);
        Assert.Equal(GraphHandleVisibility.Always, graph.Options.Nodes.HandleVisibility);
    }

    [Fact]
    public void AssigningNullOptionsThrows()
    {
        Assert.Throws<ArgumentNullException>(() => Canvas().Options = null!);
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~GraphOptionsWiringTests"`
Expected: FAIL — `NodeGraph` has no `Options`.

- [ ] **Step 3: Write the mount**

Create `NodeGraph.Options.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    private GraphOptions _options = null!;

    /// <summary>
    /// Every configurable behaviour, grouped by concern. Assigning a new instance — a preset, say —
    /// rebinds notification so the control still repaints for the options that used to repaint.
    /// </summary>
    public GraphOptions Options
    {
        get => _options;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (ReferenceEquals(_options, value))
                return;

            if (_options is { } previous)
                previous.Subscribe(static _ => { });

            _options = value;
            _options.Subscribe(OnOptionChanged);
            Invalidate();
        }
    }

    /// <summary>
    /// Maps an option change to the side effect its old property setter had. The default arm is
    /// load-bearing: most of these properties were inert auto-properties, and inventing a repaint
    /// for them would trip the invalidation counters the suite pins.
    /// </summary>
    private void OnOptionChanged(string name)
    {
        switch (name)
        {
            default:
                break;
        }
    }

    /// <summary>Called from the constructor before any option is read.</summary>
    private void InitialiseOptions()
    {
        _options = new GraphOptions();
        _options.Subscribe(OnOptionChanged);
    }
}
```

- [ ] **Step 4: Call the initialiser from the constructor**

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs`, find the constructor and add `InitialiseOptions();` as its **first** statement, before any other field setup, so no later initialiser can read a null `Options`.

- [ ] **Step 5: Run tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~GraphOptionsWiringTests"`
Expected: PASS, 3 tests.

- [ ] **Step 6: Run the NodeGraph suite for regressions**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraph"`
Expected: PASS — no NodeGraph test changes behaviour yet.

- [ ] **Step 7: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Options.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs tests/Darkraise.Tests/Win32UI/GraphOptionsWiringTests.cs
git commit -m "feat(nodegraph): mount the options object on the control"
```

---

### Task 3: Forward the interaction properties

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.AutoPan.cs:9`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Guides.cs:12`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.DragMode.cs:24`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs:120`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Viewport.cs:124,145`
- Test: `tests/Darkraise.Tests/Win32UI/GraphOptionsForwardingTests.cs`

**Interfaces:**
- Consumes: `NodeGraph.Options` from Task 2.
- Produces: nothing new. `AutoPan`, `AlignmentGuides`, `CanvasDragMode`, `CanvasContextMenu`, `IsValidConnection` and `Interactive` become forwarders onto `Options.Interaction`.

**Implementer:** dcc-superpower-companions:impl-opus-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4
**Approach:** inline - skip 3: the spec chose forwarders sharing the group's backing field

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/GraphOptionsForwardingTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class GraphOptionsForwardingTests
{
    public GraphOptionsForwardingTests() => ThemeManager.Initialize();

    private static NodeGraph Canvas(int w = 800, int h = 600)
    {
        var graph = new NodeGraph { Width = w, Height = h, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, w, h));
        return graph;
    }

    [Fact]
    public void InteractionPropertiesReadThroughToTheGroup()
    {
        var graph = Canvas();

        graph.Options.Interaction.AutoPan = false;
        graph.Options.Interaction.AlignmentGuides = false;
        graph.Options.Interaction.CanvasDragMode = CanvasDragMode.Pan;
        graph.Options.Interaction.Interactive = false;

        Assert.False(graph.AutoPan);
        Assert.False(graph.AlignmentGuides);
        Assert.Equal(CanvasDragMode.Pan, graph.CanvasDragMode);
        Assert.False(graph.Interactive);
    }

    [Fact]
    public void InteractionPropertiesWriteThroughToTheGroup()
    {
        var graph = Canvas();

        graph.AutoPan = false;
        graph.AlignmentGuides = false;
        graph.CanvasDragMode = CanvasDragMode.Pan;
        graph.Interactive = false;

        Assert.False(graph.Options.Interaction.AutoPan);
        Assert.False(graph.Options.Interaction.AlignmentGuides);
        Assert.Equal(CanvasDragMode.Pan, graph.Options.Interaction.CanvasDragMode);
        Assert.False(graph.Options.Interaction.Interactive);
    }

    [Fact]
    public void DelegatePropertiesForwardBothWays()
    {
        var graph = Canvas();
        Func<GraphConnection, bool> validator = _ => false;

        graph.IsValidConnection = validator;
        Assert.Same(validator, graph.Options.Interaction.IsValidConnection);

        graph.Options.Interaction.IsValidConnection = null;
        Assert.Null(graph.IsValidConnection);
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~GraphOptionsForwardingTests"`
Expected: FAIL — the control's properties still use private fields, so writing the group does not change them.

- [ ] **Step 3: Replace each property with a forwarder**

In `NodeGraph.AutoPan.cs`, replace the `AutoPan` property (keeping the doc comment):

```csharp
    /// <summary>Scroll the viewport while a pointer gesture sits near the canvas edge. Default true.</summary>
    public bool AutoPan
    {
        get => Options.Interaction.AutoPan;
        set => Options.Interaction.AutoPan = value;
    }
```

In `NodeGraph.Guides.cs`:

```csharp
    public bool AlignmentGuides
    {
        get => Options.Interaction.AlignmentGuides;
        set => Options.Interaction.AlignmentGuides = value;
    }
```

In `NodeGraph.DragMode.cs`:

```csharp
    public CanvasDragMode CanvasDragMode
    {
        get => Options.Interaction.CanvasDragMode;
        set => Options.Interaction.CanvasDragMode = value;
    }
```

In `NodeGraph.Interaction.cs`:

```csharp
    public Func<GraphContextEventArgs, ContextMenu?>? CanvasContextMenu
    {
        get => Options.Interaction.CanvasContextMenu;
        set => Options.Interaction.CanvasContextMenu = value;
    }
```

In `NodeGraph.Viewport.cs`, replace `IsValidConnection` and `Interactive`. `Interactive` currently has a body — read its existing setter first and **keep whatever side effect it performs**, moving only the storage:

```csharp
    /// <summary>Final say on whether a proposed link may be created. Runs after structural checks.</summary>
    public Func<GraphConnection, bool>? IsValidConnection
    {
        get => Options.Interaction.IsValidConnection;
        set => Options.Interaction.IsValidConnection = value;
    }
```

`Interactive` is the one with real work in its setter: on being turned off it calls `CancelActiveGesture()` and clears `_pressClearedSelection`, because locking a graph must freeze the selection as it stands. That work moves to `OnOptionChanged`, which reads the group for the new value:

```csharp
    public bool Interactive
    {
        get => Options.Interaction.Interactive;
        set => Options.Interaction.Interactive = value;
    }
```

and in `NodeGraph.Options.cs`:

```csharp
            case nameof(GraphInteractionOptions.Interactive):
                if (!Options.Interaction.Interactive)
                {
                    CancelActiveGesture();

                    // Panning is deliberately not cancelled — a locked graph stays navigable — but
                    // the click-to-clear armed at press time is a selection change, and locking is
                    // meant to freeze the selection as it stands.
                    _pressClearedSelection = false;
                }
                break;
```

Read `NodeGraph.Viewport.cs:145` in full and copy the whole setter tail; it continues past the lines shown here. Delete every private backing field these properties used, so no parallel copy survives.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~GraphOptionsForwardingTests"`
Expected: PASS, 3 tests.

- [ ] **Step 5: Run the NodeGraph suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraph"`
Expected: PASS. A failure here means a forwarder changed a side effect — fix the forwarder, never the test.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph tests/Darkraise.Tests/Win32UI/GraphOptionsForwardingTests.cs
git commit -m "refactor(nodegraph): forward interaction options to the group"
```

---

### Task 4: Forward the viewport properties

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Viewport.cs:28,48-78,80-84,126`
- Test: `tests/Darkraise.Tests/Win32UI/GraphOptionsForwardingTests.cs` (add)

**Interfaces:**
- Consumes: `NodeGraph.Options` from Task 2.
- Produces: nothing new. `SnapToGrid`, `SnapGrid`, `FitViewOnLoad`, `DetailFloor`, `MinZoom` and `MaxZoom` become forwarders onto `Options.Viewport`, with `SetZoomRange` still the sole validator of the zoom pair.

**Implementer:** dcc-superpower-companions:impl-opus-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4
**Approach:** inline - skip 3: the spec chose to preserve SetZoomRange's coupled validation

- [ ] **Step 1: Write the failing test**

Append to `GraphOptionsForwardingTests.cs`:

```csharp
    [Fact]
    public void ViewportPropertiesForwardBothWays()
    {
        var graph = Canvas();

        graph.SnapToGrid = true;
        graph.SnapGrid = new Size(20, 20);
        graph.FitViewOnLoad = true;

        Assert.True(graph.Options.Viewport.SnapToGrid);
        Assert.Equal(new Size(20, 20), graph.Options.Viewport.SnapGrid);
        Assert.True(graph.Options.Viewport.FitViewOnLoad);

        graph.Options.Viewport.SnapToGrid = false;
        Assert.False(graph.SnapToGrid);
    }

    [Fact]
    public void ZoomRangeKeepsItsPairedValidation()
    {
        var graph = Canvas();

        graph.SetZoomRange(0.25f, 4f);

        Assert.Equal(0.25f, graph.Options.Viewport.MinZoom);
        Assert.Equal(4f, graph.Options.Viewport.MaxZoom);
        Assert.Equal(0.25f, graph.MinZoom);
        Assert.Equal(4f, graph.MaxZoom);
    }
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~GraphOptionsForwardingTests"`
Expected: FAIL on the two new tests.

- [ ] **Step 3: Replace the simple three with forwarders**

In `NodeGraph.Viewport.cs`:

```csharp
    public bool SnapToGrid
    {
        get => Options.Viewport.SnapToGrid;
        set => Options.Viewport.SnapToGrid = value;
    }

    public Size SnapGrid
    {
        get => Options.Viewport.SnapGrid;
        set => Options.Viewport.SnapGrid = value;
    }

    public bool FitViewOnLoad
    {
        get => Options.Viewport.FitViewOnLoad;
        set => Options.Viewport.FitViewOnLoad = value;
    }
```

- [ ] **Step 4: Move DetailFloor's storage and side effect**

The old setter validated, stored, then called `SyncNodeHostBounds()` and `Invalidate()`. Validation already moved into `GraphViewportOptions.DetailFloor` in Task 1, so the forwarder reduces to a pair and the side effect moves to `OnOptionChanged`:

```csharp
    public float DetailFloor
    {
        get => Options.Viewport.DetailFloor;
        set => Options.Viewport.DetailFloor = value;
    }
```

and in `NodeGraph.Options.cs`:

```csharp
            case nameof(GraphViewportOptions.DetailFloor):
                SyncNodeHostBounds();
                Invalidate();
                break;
```

Delete the `_detailFloor` field. Setting `Options.Viewport.DetailFloor` directly now behaves identically to setting `graph.DetailFloor`, including the throw on a negative value.

- [ ] **Step 5: Route the zoom pair through SetZoomRange**

`MinZoom` and `MaxZoom` setters currently route through `SetZoomRange`, which validates the pair and re-clamps the viewport. Keep that: the forwarding properties read from the group, and their setters continue to call `SetZoomRange`, which is the only place that writes both group fields.

```csharp
    public float MinZoom
    {
        get => Options.Viewport.MinZoom;
        set => SetZoomRange(value, Options.Viewport.MaxZoom);
    }

    public float MaxZoom
    {
        get => Options.Viewport.MaxZoom;
        set => SetZoomRange(Options.Viewport.MinZoom, value);
    }
```

Inside `SetZoomRange`, replace the private-field writes with writes to `Options.Viewport.MinZoom` / `MaxZoom`, keeping every existing validation and viewport re-clamp untouched. Delete the private zoom fields.

- [ ] **Step 6: Run tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~GraphOptionsForwardingTests|FullyQualifiedName~NodeGraphViewportTests"`
Expected: PASS.

- [ ] **Step 7: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Viewport.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Options.cs tests/Darkraise.Tests/Win32UI/GraphOptionsForwardingTests.cs
git commit -m "refactor(nodegraph): forward viewport options to the group"
```

---

### Task 5: Forward the edge and routing properties

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Viewport.cs:84,95`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.CorridorRouting.cs:20,46,66`
- Test: `tests/Darkraise.Tests/Win32UI/GraphOptionsForwardingTests.cs` (add)

**Interfaces:**
- Consumes: `NodeGraph.Options` from Task 2.
- Produces: nothing new. `ConnectionLineRouting` forwards onto `Options.Edges.Routing` — note the rename; `SpreadStepEdges`, `RouteAroundObstacles`, `BundleFanIn` and `CorridorMargin` keep their names.

**Implementer:** dcc-superpower-companions:impl-opus-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4
**Approach:** inline - skip 3: the spec chose the rename and the group membership

- [ ] **Step 1: Write the failing test**

Append to `GraphOptionsForwardingTests.cs`:

```csharp
    [Fact]
    public void EdgePropertiesForwardBothWays()
    {
        var graph = Canvas();

        graph.ConnectionLineRouting = GraphEdgeRouting.Orthogonal;
        Assert.Equal(GraphEdgeRouting.Orthogonal, graph.Options.Edges.Routing);

        graph.Options.Edges.Routing = GraphEdgeRouting.Bezier;
        Assert.Equal(GraphEdgeRouting.Bezier, graph.ConnectionLineRouting);
    }

    [Fact]
    public void RoutingPropertiesForwardBothWays()
    {
        var graph = Canvas();

        graph.RouteAroundObstacles = true;
        graph.BundleFanIn = true;
        graph.CorridorMargin = 12f;
        graph.SpreadStepEdges = true;

        Assert.True(graph.Options.Edges.RouteAroundObstacles);
        Assert.True(graph.Options.Edges.BundleFanIn);
        Assert.Equal(12f, graph.Options.Edges.CorridorMargin);
        Assert.True(graph.Options.Edges.SpreadStepEdges);
    }
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~GraphOptionsForwardingTests"`
Expected: FAIL on the two new tests.

- [ ] **Step 3: Forward the routing enum**

In `NodeGraph.Viewport.cs`:

```csharp
    public GraphEdgeRouting ConnectionLineRouting
    {
        get => Options.Edges.Routing;
        set => Options.Edges.Routing = value;
    }
```

- [ ] **Step 4: Forward the corridor trio and SpreadStepEdges, keeping their side effects**

`CorridorMargin`, `RouteAroundObstacles`, `BundleFanIn` and `SpreadStepEdges` all end their setters with the same two calls. `CorridorMargin`'s validation and half-unit clamp already moved into the group in Task 1, so every one of these reduces to a get/set pair:

```csharp
    public bool SpreadStepEdges
    {
        get => Options.Edges.SpreadStepEdges;
        set => Options.Edges.SpreadStepEdges = value;
    }

    public bool RouteAroundObstacles
    {
        get => Options.Edges.RouteAroundObstacles;
        set => Options.Edges.RouteAroundObstacles = value;
    }

    public bool BundleFanIn
    {
        get => Options.Edges.BundleFanIn;
        set => Options.Edges.BundleFanIn = value;
    }

    public float CorridorMargin
    {
        get => Options.Edges.CorridorMargin;
        set => Options.Edges.CorridorMargin = value;
    }
```

and in `NodeGraph.Options.cs`:

```csharp
            case nameof(GraphEdgeOptions.SpreadStepEdges):
            case nameof(GraphEdgeOptions.RouteAroundObstacles):
            case nameof(GraphEdgeOptions.BundleFanIn):
            case nameof(GraphEdgeOptions.CorridorMargin):
                InvalidateEdgeGeometry();
                Invalidate();
                break;
```

`Routing` is deliberately **not** in that list: `ConnectionLineRouting` is an inert auto-property today, and giving it an invalidation here would be a new behaviour. Delete `_spreadStepEdges`, `_routeAroundObstacles`, `_bundleFanIn` and `_corridorMargin`.

- [ ] **Step 5: Run tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~GraphOptionsForwardingTests|FullyQualifiedName~NodeGraph"`
Expected: PASS.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph tests/Darkraise.Tests/Win32UI/GraphOptionsForwardingTests.cs
git commit -m "refactor(nodegraph): forward edge and routing options"
```

---

### Task 6: Forward the node and chrome properties

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Viewport.cs:108-121`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Overlay.cs:43,92`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Background.cs:29,42`
- Test: `tests/Darkraise.Tests/Win32UI/GraphOptionsForwardingTests.cs` (add)

**Interfaces:**
- Consumes: `NodeGraph.Options` from Task 2.
- Produces: nothing new. `HandleVisibility` forwards onto `Options.Nodes`; `ShowMinimap`, `ShowZoomControls`, `Background` and `BackgroundGap` onto `Options.Chrome`.

**Implementer:** dcc-superpower-companions:impl-opus-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4
**Approach:** inline - skip 3: the spec chose the group membership, including Background after the second review pass

- [ ] **Step 1: Write the failing test**

Append to `GraphOptionsForwardingTests.cs`:

```csharp
    [Fact]
    public void NodeAndChromePropertiesForwardBothWays()
    {
        var graph = Canvas();

        graph.HandleVisibility = GraphHandleVisibility.Always;
        graph.ShowMinimap = true;
        graph.ShowZoomControls = true;
        graph.Background = GraphBackground.Dots;
        graph.BackgroundGap = 24f;

        Assert.Equal(GraphHandleVisibility.Always, graph.Options.Nodes.HandleVisibility);
        Assert.True(graph.Options.Chrome.ShowMinimap);
        Assert.True(graph.Options.Chrome.ShowZoomControls);
        Assert.Equal(GraphBackground.Dots, graph.Options.Chrome.Background);
        Assert.Equal(24f, graph.Options.Chrome.BackgroundGap);

        graph.Options.Chrome.Background = GraphBackground.None;
        Assert.Equal(GraphBackground.None, graph.Background);
    }
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~GraphOptionsForwardingTests"`
Expected: FAIL on the new test.

- [ ] **Step 3: Forward the five, moving each side effect to OnOptionChanged**

`HandleVisibility` calls `Invalidate()`; `Background` and `BackgroundGap` call `InvalidateBackground()`. Those three are simple arms:

```csharp
            case nameof(GraphNodeOptions.HandleVisibility):
                Invalidate();
                break;

            case nameof(GraphChromeOptions.Background):
            case nameof(GraphChromeOptions.BackgroundGap):
                InvalidateBackground();
                break;
```

**The two overlay flags are not invalidations — they construct and destroy child panels**, so their arms carry that construction and must read the group for the new value:

```csharp
            case nameof(GraphChromeOptions.ShowZoomControls):
                if (Options.Chrome.ShowZoomControls)
                {
                    _zoomControls = new GraphZoomControls(this);
                    AddPanel(ZoomControlsPosition, _zoomControls);
                }
                else if (_zoomControls is not null)
                {
                    RemovePanelHosting(_zoomControls);
                    _zoomControls = null;
                }
                break;

            case nameof(GraphChromeOptions.ShowMinimap):
                if (Options.Chrome.ShowMinimap)
                {
                    _minimap = new GraphMinimap(this);
                    AddPanel(MinimapPosition, _minimap);
                }
                else if (_minimap is not null)
                {
                    RemovePanelHosting(_minimap);
                    _minimap = null;
                }
                break;
```

Copy the tail of each original setter exactly — read `NodeGraph.Overlay.cs:43` and `:92` in full, because each ends with work beyond the branch shown here. Each property then becomes a get/set forwarder, and `_showMinimap`, `_showZoomControls`, `_background`, `_backgroundGap` and `_handleVisibility` are deleted.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~GraphOptionsForwardingTests|FullyQualifiedName~NodeGraph"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph tests/Darkraise.Tests/Win32UI/GraphOptionsForwardingTests.cs
git commit -m "refactor(nodegraph): forward node and chrome options"
```

---

### Task 7: Migrate internal readers, then deprecate the forwarders

**Files:**
- Modify: every `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.*.cs` that reads one of the twenty-two
- Modify: the twenty-two forwarding properties, adding `[Obsolete]`
- Test: `tests/Darkraise.Tests/Win32UI/GraphOptionsForwardingTests.cs` (add the CS0618 pragma)

**Interfaces:**
- Consumes: every forwarder from Tasks 3–6.
- Produces: the deprecation surface. After this task, framework code reads `Options.<Group>.<Name>` exclusively and the forwarders exist only for external consumers.

**Implementer:** dcc-superpower-companions:impl-opus-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4
**Approach:** inline - skip 3: the spec chose forwarders-plus-Obsolete over a hard break

- [ ] **Step 1: Find every internal reader**

Run: `grep -rn "AutoPan\|AlignmentGuides\|CanvasDragMode\|IsValidConnection\|CanvasContextMenu\|Interactive\|SnapToGrid\|SnapGrid\|FitViewOnLoad\|DetailFloor\|MinZoom\|MaxZoom\|ConnectionLineRouting\|SpreadStepEdges\|RouteAroundObstacles\|BundleFanIn\|CorridorMargin\|HandleVisibility\|ShowMinimap\|ShowZoomControls\|Background\|BackgroundGap" src/Darkraise.Win32UI/Controls/NodeGraph --include=*.cs`

Known sites from the spec: `CanvasDragMode` at `NodeGraph.Interaction.cs:247`, `IsValidConnection` at `NodeGraph.Connection.cs:65` and `:173`, plus `SnapToGrid` in the node-drag path. Expect more; the grep is the authority, not this list.

- [ ] **Step 2: Rewrite each internal read to go through the group**

Replace `AutoPan` with `Options.Interaction.AutoPan`, `SnapToGrid` with `Options.Viewport.SnapToGrid`, and so on for every hit inside the framework. Do **not** touch the forwarding property definitions themselves — they are the one place that still names the old spelling.

- [ ] **Step 3: Run the NodeGraph suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraph"`
Expected: PASS. Behaviour is unchanged; only the spelling of each read moved.

- [ ] **Step 4: Add [Obsolete] to all twenty-two forwarders**

On each forwarding property, add the attribute naming its replacement, for example:

```csharp
    [Obsolete("Use Options.Interaction.AutoPan. This forwarder will be removed in a future release.")]
    public bool AutoPan
    {
        get => Options.Interaction.AutoPan;
        set => Options.Interaction.AutoPan = value;
    }
```

- [ ] **Step 5: Build and confirm the warning count is zero inside the framework**

Run: `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj -c Debug 2>&1 | grep -c "CS0618"`
Expected: `0`. A non-zero count means Step 2 missed an internal reader — fix it rather than suppressing the warning.

- [ ] **Step 6: Suppress the obsolete warning in the forwarding tests only**

`GraphOptionsForwardingTests` deliberately exercises the deprecated spellings. Wrap its body's uses with `#pragma warning disable CS0618` / `restore` so the test project stays warning-clean while still proving the forwarders work.

- [ ] **Step 7: Run the full suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug`
Expected: PASS apart from the six known load-sensitive failures listed in Global Constraints.

- [ ] **Step 8: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph tests/Darkraise.Tests/Win32UI
git commit -m "refactor(nodegraph): read options through the groups internally"
```

---

### Task 8: The phase gate — no ungrouped configuration

**Files:**
- Test: `tests/Darkraise.Tests/Win32UI/GraphOptionsGateTests.cs`

**Interfaces:**
- Consumes: `NodeGraph.Options` and every forwarder.
- Produces: the executable form of the phase-1 exit criterion. Phases 2–4 add properties; this test is what stops one being added to the control instead of a group.

**Implementer:** dcc-superpower-companions:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 0 = 1
**Approach:** inline - skip 3: the spec chose the reflection gate as the phase-1 exit criterion

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/GraphOptionsGateTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using System.Reflection;
using Darkraise.Win32UI.Controls;

public class GraphOptionsGateTests
{
    /// <summary>
    /// The phase-1 exit criterion, made executable: every public settable member on NodeGraph that
    /// is configuration must be a forwarder onto an options group, which is exactly the set marked
    /// [Obsolete]. A new configuration property added to the control instead of a group fails here.
    /// Members listed below are not configuration -- they are content, geometry or control state.
    /// </summary>
    [Fact]
    public void EveryConfigurationPropertyIsAForwarder()
    {
        string[] notConfiguration =
        [
            "Options", "Nodes", "Edges", "Annotations", "Viewport", "Selection",
            "Width", "Height", "Name", "Tag", "Parent", "IsVisualNode", "OwnerWindow",
        ];

        var offenders = typeof(NodeGraph)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(p => p.CanWrite && p.SetMethod!.IsPublic)
            .Where(p => !notConfiguration.Contains(p.Name))
            .Where(p => p.GetCustomAttribute<ObsoleteAttribute>() is null)
            .Select(p => p.Name)
            .OrderBy(n => n)
            .ToList();

        Assert.Empty(offenders);
    }
}
```

- [ ] **Step 2: Run it and read the failure**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~GraphOptionsGateTests"`
Expected: either PASS, or FAIL listing property names. **Each listed name is a decision, not a nuisance:** it is either configuration that Tasks 3–6 missed — migrate it — or it is control state, in which case add it to `notConfiguration` with a comment saying why. Do not blanket-add names to make the test green.

- [ ] **Step 3: Resolve every offender**

Migrate or exempt each, one at a time, re-running the test after each.

- [ ] **Step 4: Run the full suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug`
Expected: PASS apart from the six known load-sensitive failures.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Tests/Win32UI/GraphOptionsGateTests.cs src/Darkraise.Win32UI/Controls/NodeGraph
git commit -m "test(nodegraph): gate configuration behind the options groups"
```

---

### Task 9: Preset factory scaffolding

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphPresets.cs`
- Test: `tests/Darkraise.Tests/Win32UI/GraphPresetTests.cs`

**Interfaces:**
- Consumes: `GraphOptions` and its groups from Task 1.
- Produces: `GraphOptions.N8n()`, `GraphOptions.DrawIo()`, `GraphOptions.Uml()`, `GraphOptions.RScript()`. Phases 2–4 extend each factory as new options land; the values set here are only those that exist in phase 1.

**Implementer:** dcc-superpower-companions:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2
**Approach:** inline - skip 3: the spec's preset table fixes every value

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/GraphPresetTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class GraphPresetTests
{
    [Fact]
    public void N8nSnapsToGridAndAlwaysShowsHandles()
    {
        var options = GraphOptions.N8n();

        Assert.True(options.Viewport.SnapToGrid);
        Assert.Equal(GraphHandleVisibility.Always, options.Nodes.HandleVisibility);
        Assert.Equal(GraphEdgeRouting.Bezier, options.Edges.Routing);
    }

    [Fact]
    public void DrawIoAndUmlRouteOrthogonally()
    {
        Assert.Equal(GraphEdgeRouting.Orthogonal, GraphOptions.DrawIo().Edges.Routing);
        Assert.Equal(GraphEdgeRouting.Orthogonal, GraphOptions.Uml().Edges.Routing);
        Assert.True(GraphOptions.DrawIo().Viewport.SnapToGrid);
    }

    [Fact]
    public void RScriptLeavesTheGridOff()
    {
        var options = GraphOptions.RScript();

        Assert.False(options.Viewport.SnapToGrid);
        Assert.Equal(GraphHandleVisibility.OnHover, options.Nodes.HandleVisibility);
    }

    [Fact]
    public void EachCallReturnsAnIndependentInstance()
    {
        var first = GraphOptions.N8n();
        var second = GraphOptions.N8n();

        first.Viewport.SnapToGrid = false;

        Assert.True(second.Viewport.SnapToGrid);
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~GraphPresetTests"`
Expected: FAIL — the factories do not exist.

- [ ] **Step 3: Write the factories**

Create `Options/GraphPresets.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Starting points, not modes. Each returns a fresh, fully mutable <see cref="GraphOptions"/> —
/// assign one and then override whatever you like. Phases 2-4 of spec 5 extend these factories as
/// the connect-mode and node-sizing options land; today they set only what exists.
/// </summary>
public sealed partial class GraphOptions
{
    /// <summary>Fixed ports, bezier links, snapped grid, handles always visible.</summary>
    public static GraphOptions N8n()
    {
        var options = new GraphOptions();
        options.Edges.Routing = GraphEdgeRouting.Bezier;
        options.Nodes.HandleVisibility = GraphHandleVisibility.Always;
        options.Viewport.SnapToGrid = true;
        options.Viewport.SnapGrid = new Size(16, 16);
        return options;
    }

    /// <summary>Orthogonal links on a snapped grid, connect affordances on hover.</summary>
    public static GraphOptions DrawIo()
    {
        var options = new GraphOptions();
        options.Edges.Routing = GraphEdgeRouting.Orthogonal;
        options.Nodes.HandleVisibility = GraphHandleVisibility.OnHover;
        options.Viewport.SnapToGrid = true;
        options.Viewport.SnapGrid = new Size(10, 10);
        options.Interaction.AlignmentGuides = true;
        return options;
    }

    /// <summary>As draw.io, on a coarser grid; the diagram kinds differ more in later phases.</summary>
    public static GraphOptions Uml()
    {
        var options = new GraphOptions();
        options.Edges.Routing = GraphEdgeRouting.Orthogonal;
        options.Nodes.HandleVisibility = GraphHandleVisibility.OnHover;
        options.Viewport.SnapToGrid = true;
        options.Viewport.SnapGrid = new Size(15, 15);
        return options;
    }

    /// <summary>
    /// The script canvas. Deliberately conservative: the grid stays off, and edge attachment is
    /// left to the app's own per-node logic, because forcing it graph-wide would change anchoring,
    /// routing, and the corpus baselines that must not move.
    /// </summary>
    public static GraphOptions RScript()
    {
        var options = new GraphOptions();
        options.Nodes.HandleVisibility = GraphHandleVisibility.OnHover;
        options.Viewport.SnapToGrid = false;
        return options;
    }
}
```

`GraphOptions` is already declared `partial` in Task 1, so this file extends it directly.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~GraphPresetTests"`
Expected: PASS, 4 tests.

- [ ] **Step 5: Run the full suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug`
Expected: PASS apart from the six known load-sensitive failures.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphPresets.cs src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphOptions.cs tests/Darkraise.Tests/Win32UI/GraphPresetTests.cs
git commit -m "feat(nodegraph): add the preset factories"
```

---

## Phase exit criteria

- `GraphOptionsGateTests` passes: no public settable configuration property remains on `NodeGraph` without a group behind it.
- `dotnet build` reports zero CS0618 warnings inside `Darkraise.Win32UI`.
- The full suite passes apart from the six known load-sensitive failures.
- No test in the existing suite was modified to accommodate this phase. A pinned invalidation counter that moved is a regression, not a test to update.

## What phase 1 deliberately does not do

- No new options. `ConnectMode`, `CenterGripRadius`, `PerimeterHoverBand`, `Chrome`, `Padding`, `MinSize` and `LabelInFootprint` arrive with the features that read them.
- No JSON change. Schema stays at 3; the version-4 inherit rule lands in phase 3 with the first nullable per-node property.
- No modder change. The script canvas keeps setting the deprecated spellings, which still work.
