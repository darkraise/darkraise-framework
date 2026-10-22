# NodeGraph Spec 3a — Shapes and Edges Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

> **Implementer assignments:** each task names its implementer agent in an
> `**Implementer:**` line. When executing with
> superpowers:subagent-driven-development, REQUIRED SUB-SKILL:
> dcc-superpower-companions:dispatching-tiered-implementers. Under
> superpowers:executing-plans these lines are inert; ignore them.

**Goal:** Give `NodeGraph` built-in shape nodes (basic, UML structural, BPMN), perimeter-attached edges, edge dash styles, an extended marker set and editable waypoints — milestones M1–M3 of Spec 3.

**Architecture:** Shapes are one more registered node type, `"shape"`, whose content control paints from `GraphNode.Shape` / `Style` / `ShapeData` through a per-shape `IShapeGeometry` that also answers "where does an edge meet this outline". Edge styling is additive on `GraphEdge`; routers take an optional waypoint list through `EdgeRouteContext`. Nothing on the existing custom-content path changes shape.

**Tech Stack:** C# / .NET 10 (`net10.0-windows`), Darkraise.Win32UI retained-mode control tree, Direct2D through `IDrawingContext`, xUnit headless tests with `RecordingDrawingContext` + `VisualTreeRenderer`.

**Spec:** `docs/superpowers/specs/2026-08-25-win32ui-nodegraph-spec3-diagramming-design.md` (commit `69a2310b`). Plan 3b covers M4–M5.

## Global Constraints

- **Namespace:** every new file under `src/Darkraise.Win32UI/Controls/NodeGraph/` (including the `Shapes/` subfolder) declares `namespace Darkraise.Win32UI.Controls;` — no `.NodeGraph` segment (Spec 2 §10: a `Controls.NodeGraph` namespace collides with the `NodeGraph` type and produces CS0118 in consumers).
- **Theming:** no literal colours in controls. Inside a `Control` subclass use the protected `Tokens` accessor (`Tokens.Surface2`, `Tokens.Border`, `Tokens.Foreground`, `Tokens.SurfaceSunken`, `Tokens.Primary.Base`, `Tokens.FontFamily`, `Tokens.FontSizeBody`, `Tokens.FontSizeCaption`); in static code use `ThemeManager.Current`. Geometry constants that are not colours carry `[ThemeExempt("...")]` when the DRUI020 analyzer flags them, exactly as `NodeGraph.EdgeDecoration.cs` does for `MarkerLength`.
- **Test baseline (measured 2026-08-25 on `master` at `69a2310b`):** `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug` → **10,600 passed, 3 failed, 1 skipped**. The three failures are all in `CalendarRangeFocusTests` and predate this plan; they are not to be fixed here and must not be joined by any new failure. Passed count must only rise.
- **Build:** `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj -c Debug` must report 0 errors and no new warnings against the count at task start. Run `dotnet build-server shutdown` after every build or test session.
- **Commits:** `<type>(<scope>): <subject>` with scope `nodegraph`, imperative, ≤50 chars. One commit per task, only the task's files. `docs/superpowers` is git-ignored in this repo; plan/spec files are force-added (`git add -f`), source files are not affected.
- **Test conventions:** class in `tests/Darkraise.Tests/Win32UI/`, namespace `Darkraise.Tests.Win32UI`, `[Collection("ThemeManager")]` with `ThemeManager.Initialize()` in the constructor for any test that paints or reads tokens. A graph is made paintable with `Width = 800, Height = 600, IsVisualNode = true` and `graph.ArrangeOverride(new Rectangle(0, 0, 800, 600))`; painting goes through `VisualTreeRenderer.Render(graph, ctx, 800, 600)` into a `RecordingDrawingContext`.
- **Spec correction carried here:** Spec 3 §5.2 says marker length "scales linearly with StrokeWidth (existing behaviour)". It does not today — `PaintMarker` uses the constants `MarkerLength = 10f` and `MarkerHalfWidth = 5f` regardless of width. Task 11 introduces the scaling: the constants are multiplied by `thickness / 2f`, so the default 2-unit stroke keeps today's size exactly.

---

## File Structure

| File | Responsibility | Task |
|---|---|---|
| `Controls/NodeGraph/GraphShape.cs` | The shape enum, three sets | 1 |
| `Controls/NodeGraph/GraphDash.cs` | `GraphDash` enum + `GraphDashStyles.Resolve` | 1 |
| `Controls/NodeGraph/EdgeAttachment.cs`, `LabelPlacement.cs`, `BpmnEventIcon.cs`, `BpmnTaskMarker.cs` | One enum per file | 1 |
| `Controls/NodeGraph/GraphNodeStyle.cs` | Nullable style fields, notifies its node | 1 |
| `Controls/NodeGraph/GraphShapeData.cs` | Compartments / stereotype / BPMN icon data | 1 |
| `Controls/NodeGraph/GraphNode.cs` | `Shape`, `Style`, `ShapeData`, `EdgeAttachment` | 2 |
| `Controls/NodeGraph/NodeGraph.cs` | `OnNodeShapeChanged`, `"shape"` registration | 2, 5 |
| `Controls/NodeGraph/Shapes/ShapeRect.cs`, `IShapeGeometry.cs`, `ShapeGeometryRegistry.cs`, `ShapeMath.cs` | Geometry contract, registry, ray/polygon maths | 3 |
| `Controls/NodeGraph/Shapes/BasicShapes.cs` | Polygon and ellipse shapes | 3 |
| `Controls/NodeGraph/Shapes/CurvedShapes.cs` | Cylinder, document, cloud, text, sticky | 4 |
| `Controls/NodeGraph/ShapeContent.cs` | The `"shape"` content control | 5 |
| `Controls/NodeGraph/GraphNodeHost.cs` | Chrome suppressed for shape nodes | 5 |
| `Controls/NodeGraph/NodeGraph.Perimeter.cs` | `EndpointFor`, side derivation, grips | 6, 7 |
| `Controls/NodeGraph/NodeGraph.EdgeRendering.cs` | `PathFor` through `EndpointFor` | 6 |
| `Controls/NodeGraph/NodeGraph.Reconnect.cs` | Reconnect hit through `EndpointFor` | 6 |
| `Controls/NodeGraph/NodeGraph.Connection.cs` | Grip connections, perimeter snap target | 7 |
| `Controls/NodeGraph/Shapes/UmlShapes.cs` | UML geometry + decorations | 8 |
| `Controls/NodeGraph/Shapes/BpmnShapes.cs` | BPMN geometry + decorations | 9, 10 |
| `Controls/NodeGraph/GraphEdge.cs` | `Dash`, `CustomDash`, `CornerRadius`, `Waypoints` | 11, 13 |
| `Controls/NodeGraph/GraphMarker.cs`, `NodeGraph.EdgeDecoration.cs` | Nine new markers, width scaling | 12 |
| `Controls/NodeGraph/GraphPointCollection.cs`, `IEdgeRouter.cs`, routers | Waypoints in routing | 13 |
| `Controls/NodeGraph/NodeGraph.Waypoints.cs`, `NodeGraph.Interaction.cs`, `NodeGraphEvents.cs` | Waypoint grips and editing | 14 |
| `Controls/NodeGraph/NodeGraph.Json.cs` | Schema version 3 | 15 |
| `Builder/NodeGraphBuilder.cs`, `samples/.../NodeGraphDemos.cs` | Fluent helpers, three demo diagrams | 16 |

---

### Task 1: Shape, dash and style model types

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphShape.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphDash.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/EdgeAttachment.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/LabelPlacement.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/BpmnEventIcon.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/BpmnTaskMarker.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeStyle.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphShapeData.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphShapeModelTests.cs`

**Interfaces:**
- Consumes: `Darkraise.Win32UI.Graphics.Color`, `Darkraise.Win32UI.Graphics.DashStyle`.
- Produces: `enum GraphShape`, `enum GraphDash { Solid, Dashed, Dotted, Custom }`, `static class GraphDashStyles { static DashStyle Resolve(GraphDash dash, DashStyle? custom) }`, `enum EdgeAttachment { Fixed, Perimeter }`, `enum LabelPlacement { Inside, Below, Above }`, `enum BpmnEventIcon { None, Message, Timer, Error }`, `enum BpmnTaskMarker { None, User, Service, Script, SubProcess }`, `sealed class GraphNodeStyle` (nullable `Fill`, `Stroke`, `StrokeWidth`, `CornerRadius`, `TextColor`, `FontSize`; `Dash`, `CustomDash`, `LabelPlacement`; `internal Action? Changed`), `sealed class GraphShapeData` (`Compartments`, `Stereotype`, `EventIcon`, `TaskMarker`; `internal Action? Changed`).

**Implementer:** dcc-superpower-companions:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

public class NodeGraphShapeModelTests
{
    [Fact]
    public void StyleNotifiesOnEveryFieldChange()
    {
        var style = new GraphNodeStyle();
        int changes = 0;
        style.Changed = () => changes++;

        style.Fill = new Color(1, 2, 3);
        style.Stroke = new Color(4, 5, 6);
        style.StrokeWidth = 3f;
        style.Dash = GraphDash.Dashed;
        style.CustomDash = DashStyle.Dash(2f, 2f);
        style.CornerRadius = 8f;
        style.TextColor = new Color(7, 8, 9);
        style.FontSize = 14f;
        style.LabelPlacement = LabelPlacement.Below;

        Assert.Equal(9, changes);
    }

    [Fact]
    public void StyleDoesNotNotifyForANoOpWrite()
    {
        var style = new GraphNodeStyle { Fill = new Color(1, 2, 3) };
        int changes = 0;
        style.Changed = () => changes++;

        style.Fill = new Color(1, 2, 3);
        style.Dash = GraphDash.Solid;

        Assert.Equal(0, changes);
    }

    [Fact]
    public void ShapeDataNotifiesAndCopiesCompartments()
    {
        var data = new GraphShapeData();
        int changes = 0;
        data.Changed = () => changes++;
        var source = new List<IReadOnlyList<string>> { new[] { "+ name: string" }, new[] { "+ Save()" } };

        data.Compartments = source;
        source.Clear();

        Assert.Equal(2, data.Compartments.Count);
        Assert.Equal(1, changes);
    }

    [Theory]
    [InlineData(GraphDash.Solid, true)]
    [InlineData(GraphDash.Dashed, false)]
    [InlineData(GraphDash.Dotted, false)]
    public void ResolveMapsTheNamedDashes(GraphDash dash, bool solid)
    {
        var resolved = GraphDashStyles.Resolve(dash, null);
        Assert.Equal(solid, resolved.Equals(DashStyle.Solid));
    }

    [Fact]
    public void ResolveUsesTheCustomPatternOnlyForCustom()
    {
        var custom = DashStyle.Dash(9f, 1f);
        Assert.Equal(custom, GraphDashStyles.Resolve(GraphDash.Custom, custom));
        Assert.Equal(DashStyle.Solid, GraphDashStyles.Resolve(GraphDash.Custom, null));
        Assert.NotEqual(custom, GraphDashStyles.Resolve(GraphDash.Dashed, custom));
    }

    [Fact]
    public void TheShapeEnumCarriesAllThreeSets()
    {
        var names = Enum.GetNames<GraphShape>();
        Assert.Contains("StickyNote", names);
        Assert.Contains("UmlClass", names);
        Assert.Contains("BpmnLane", names);
        Assert.Equal(32, names.Length);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphShapeModelTests"`
Expected: build errors — `GraphNodeStyle`, `GraphShape`, `GraphDashStyles` do not exist.

- [ ] **Step 3: Write the enums**

`GraphShape.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>
/// The outline a built-in <c>"shape"</c> node paints and attaches edges to. Grouped by set; the
/// prefix is the set, and <see cref="ShapeGeometryRegistry"/> maps every member to its geometry.
/// </summary>
public enum GraphShape
{
    // Basic flowchart
    Rectangle,
    RoundedRectangle,
    Ellipse,
    Diamond,
    Parallelogram,
    Hexagon,
    Triangle,
    Cylinder,
    Document,
    Cloud,
    Text,
    StickyNote,

    // UML structural
    UmlClass,
    UmlInterface,
    UmlPackage,
    UmlComponent,
    UmlActor,
    UmlUseCase,
    UmlNote,

    // BPMN
    BpmnStartEvent,
    BpmnIntermediateEvent,
    BpmnEndEvent,
    BpmnTask,
    BpmnSubProcess,
    BpmnExclusiveGateway,
    BpmnParallelGateway,
    BpmnInclusiveGateway,
    BpmnEventGateway,
    BpmnDataObject,
    BpmnDataStore,
    BpmnPool,
    BpmnLane,
}
```

`GraphDash.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>A stroke's dash pattern. <see cref="Custom"/> reads the owner's <c>CustomDash</c>.</summary>
public enum GraphDash
{
    Solid,
    Dashed,
    Dotted,
    Custom,
}

/// <summary>
/// The one place a <see cref="GraphDash"/> becomes a <see cref="DashStyle"/>, so an edge and a shape
/// outline dash identically. Pattern lengths are in stroke-width multiples, which is how the
/// Direct2D stroke style the context builds interprets them.
/// </summary>
public static class GraphDashStyles
{
    public static DashStyle Resolve(GraphDash dash, DashStyle? custom) =>
        dash switch
        {
            GraphDash.Dashed => DashStyle.Dash(4f, 3f),
            GraphDash.Dotted => DashStyle.Dash(1f, 2f),
            GraphDash.Custom => custom ?? DashStyle.Solid,
            _ => DashStyle.Solid,
        };
}
```

`EdgeAttachment.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Where an edge meets a node. <see cref="Fixed"/> uses the node's handles; <see cref="Perimeter"/>
/// computes the point on the node's outline facing the other end, ignoring handle ids.
/// </summary>
public enum EdgeAttachment
{
    Fixed,
    Perimeter,
}
```

`LabelPlacement.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>Where a shape's label is drawn relative to its outline.</summary>
public enum LabelPlacement
{
    Inside,
    Below,
    Above,
}
```

`BpmnEventIcon.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>The glyph inside a BPMN event circle. Limited to the three every process uses.</summary>
public enum BpmnEventIcon
{
    None,
    Message,
    Timer,
    Error,
}
```

`BpmnTaskMarker.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>The small marker in a BPMN task's top-left corner naming its kind.</summary>
public enum BpmnTaskMarker
{
    None,
    User,
    Service,
    Script,
    SubProcess,
}
```

- [ ] **Step 4: Write the style and data classes**

`GraphNodeStyle.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// How a <c>"shape"</c> node paints. Every colour and metric is nullable and a null resolves to
/// the theme at paint time, so an unstyled shape follows a theme switch and a styled one keeps
/// its author's choice. Setters notify through <see cref="Changed"/>, which <see cref="GraphNode"/>
/// wires to its own restyle notification — nothing repaints on its own in a retained tree.
/// </summary>
public sealed class GraphNodeStyle
{
    internal Action? Changed { get; set; }

    private Color? _fill;

    public Color? Fill
    {
        get => _fill;
        set => Set(ref _fill, value);
    }

    private Color? _stroke;

    public Color? Stroke
    {
        get => _stroke;
        set => Set(ref _stroke, value);
    }

    private float? _strokeWidth;

    /// <summary>Outline thickness in graph units; null resolves to 1.5.</summary>
    public float? StrokeWidth
    {
        get => _strokeWidth;
        set => Set(ref _strokeWidth, value);
    }

    private GraphDash _dash;

    public GraphDash Dash
    {
        get => _dash;
        set => Set(ref _dash, value);
    }

    private DashStyle? _customDash;

    /// <summary>Read only when <see cref="Dash"/> is <see cref="GraphDash.Custom"/>.</summary>
    public DashStyle? CustomDash
    {
        get => _customDash;
        set => Set(ref _customDash, value);
    }

    private float? _cornerRadius;

    /// <summary>Corner radius for the shapes that have corners; null resolves to the theme's medium radius.</summary>
    public float? CornerRadius
    {
        get => _cornerRadius;
        set => Set(ref _cornerRadius, value);
    }

    private Color? _textColor;

    public Color? TextColor
    {
        get => _textColor;
        set => Set(ref _textColor, value);
    }

    private float? _fontSize;

    public float? FontSize
    {
        get => _fontSize;
        set => Set(ref _fontSize, value);
    }

    private LabelPlacement _labelPlacement;

    public LabelPlacement LabelPlacement
    {
        get => _labelPlacement;
        set => Set(ref _labelPlacement, value);
    }

    private void Set<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        Changed?.Invoke();
    }
}
```

`GraphShapeData.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>
/// The text and glyph data a shape can carry beyond its label: UML compartments, a stereotype, a
/// BPMN event icon or task marker. Shapes that do not use a field ignore it. Compartments are
/// copied on assignment so a caller's list cannot change the shape behind its back.
/// </summary>
public sealed class GraphShapeData
{
    internal Action? Changed { get; set; }

    private IReadOnlyList<IReadOnlyList<string>> _compartments = [];

    /// <summary>One list of lines per compartment, top to bottom. A UML class reads attributes
    /// then operations; a BPMN pool reads its title from the first line of the first compartment.</summary>
    public IReadOnlyList<IReadOnlyList<string>> Compartments
    {
        get => _compartments;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _compartments = value.Select(lines => (IReadOnlyList<string>)lines.ToArray()).ToArray();
            Changed?.Invoke();
        }
    }

    private string? _stereotype;

    /// <summary>Drawn as «stereotype» above the label on UML shapes.</summary>
    public string? Stereotype
    {
        get => _stereotype;
        set
        {
            if (_stereotype == value)
                return;
            _stereotype = value;
            Changed?.Invoke();
        }
    }

    private BpmnEventIcon _eventIcon;

    public BpmnEventIcon EventIcon
    {
        get => _eventIcon;
        set
        {
            if (_eventIcon == value)
                return;
            _eventIcon = value;
            Changed?.Invoke();
        }
    }

    private BpmnTaskMarker _taskMarker;

    public BpmnTaskMarker TaskMarker
    {
        get => _taskMarker;
        set
        {
            if (_taskMarker == value)
                return;
            _taskMarker = value;
            Changed?.Invoke();
        }
    }
}
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphShapeModelTests"`
Expected: 6 passed. If `DashStyle` does not implement value equality, the two `Resolve` tests fail on `Equals`; in that case compare through `GraphDashStyles.Resolve(...).IsSolid`-style checks is not possible from the test project (the members are internal), so add `public bool Equals(DashStyle other)`/`GetHashCode` overrides to `DashStyle` comparing pattern and offset — a five-line addition in `Graphics/DashStyle.cs` that belongs to this task.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/GraphShape.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphDash.cs src/Darkraise.Win32UI/Controls/NodeGraph/EdgeAttachment.cs src/Darkraise.Win32UI/Controls/NodeGraph/LabelPlacement.cs src/Darkraise.Win32UI/Controls/NodeGraph/BpmnEventIcon.cs src/Darkraise.Win32UI/Controls/NodeGraph/BpmnTaskMarker.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeStyle.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphShapeData.cs tests/Darkraise.Tests/Win32UI/NodeGraphShapeModelTests.cs
git commit -m "feat(nodegraph): add shape, dash and style model types"
```

---

### Task 2: Shape properties on GraphNode

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNode.cs` (after the `Label` property, before `Tag`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs` (beside `OnNodeRestyled`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphShapeModelTests.cs`

**Interfaces:**
- Consumes: Task 1's types.
- Produces: `GraphNode.Shape : GraphShape?`, `GraphNode.Style : GraphNodeStyle` (never null), `GraphNode.ShapeData : GraphShapeData?`, `GraphNode.EdgeAttachment : EdgeAttachment`; `internal void NodeGraph.OnNodeShapeChanged(GraphNode node)` which evicts the node's edge geometry and restyles its host.

**Implementer:** dcc-superpower-companions:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Add the failing tests** to `NodeGraphShapeModelTests`

```csharp
    [Fact]
    public void ANodeStartsWithNoShapeAndAnEmptyStyle()
    {
        var node = new GraphNode();
        Assert.Null(node.Shape);
        Assert.NotNull(node.Style);
        Assert.Null(node.ShapeData);
        Assert.Equal(EdgeAttachment.Fixed, node.EdgeAttachment);
    }

    [Fact]
    public void ShapeAndStyleChangesReachTheOwningGraph()
    {
        var graph = new NodeGraph();
        var node = new GraphNode { Id = "a" };
        graph.Nodes.Add(node);
        int before = graph.RestyleCountForTests;

        node.Shape = GraphShape.Ellipse;
        node.Style.Fill = new Color(1, 2, 3);
        node.ShapeData = new GraphShapeData();
        node.ShapeData.Stereotype = "entity";
        node.EdgeAttachment = EdgeAttachment.Perimeter;

        Assert.Equal(before + 5, graph.RestyleCountForTests);
    }

    [Fact]
    public void AShapeChangeEvictsIncidentEdgeGeometry()
    {
        var graph = new NodeGraph { Width = 800, Height = 600, IsVisualNode = true };
        graph.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 800, 600));
        graph.Nodes.Add(new GraphNode { Id = "a", X = 0f, Y = 0f, Width = 100f, Height = 50f });
        graph.Nodes.Add(new GraphNode { Id = "b", X = 300f, Y = 200f, Width = 100f, Height = 50f });
        graph.Edges.Add(new GraphEdge { Id = "e", SourceId = "a", TargetId = "b" });
        _ = graph.PathFor(graph.Edges["e"]!);
        int rebuilds = graph.EdgeGeometryRebuildCountForTests;

        graph.Nodes["a"]!.EdgeAttachment = EdgeAttachment.Perimeter;
        _ = graph.PathFor(graph.Edges["e"]!);

        Assert.Equal(rebuilds + 1, graph.EdgeGeometryRebuildCountForTests);
    }
```

The last test needs the `[Collection("ThemeManager")]` attribute and a constructor calling `ThemeManager.Initialize()` on the class, plus `using Darkraise.Win32UI.Theming;` — add them now.

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphShapeModelTests"`
Expected: build error — `GraphNode` has no `Shape`.

- [ ] **Step 3: Add the properties to `GraphNode`**

Change the constructor and add the block below after `Label`:

```csharp
    public GraphNode()
    {
        Handles = new GraphHandleCollection(this);
        Style = new GraphNodeStyle { Changed = () => Owner?.OnNodeRestyled(this) };
    }
```

```csharp
    private GraphShape? _shape;

    /// <summary>
    /// The outline a built-in <c>"shape"</c> node paints. Null on every other node type, which
    /// ignore it. A change moves the perimeter, so incident edge geometry is evicted as well as
    /// the host restyled.
    /// </summary>
    public GraphShape? Shape
    {
        get => _shape;
        set
        {
            if (_shape == value)
                return;
            _shape = value;
            Owner?.OnNodeShapeChanged(this);
        }
    }

    /// <summary>Paint style for a <c>"shape"</c> node. Always present; every field nullable.</summary>
    public GraphNodeStyle Style { get; }

    private GraphShapeData? _shapeData;

    /// <summary>Compartments, stereotype and BPMN glyph data. Null means none.</summary>
    public GraphShapeData? ShapeData
    {
        get => _shapeData;
        set
        {
            if (ReferenceEquals(_shapeData, value))
                return;
            if (_shapeData is not null)
                _shapeData.Changed = null;
            _shapeData = value;
            if (_shapeData is not null)
                _shapeData.Changed = () => Owner?.OnNodeRestyled(this);
            Owner?.OnNodeRestyled(this);
        }
    }

    private EdgeAttachment _edgeAttachment;

    /// <summary>
    /// Whether edges meet this node at its handles or on its outline. A change moves every incident
    /// edge's endpoint, so it evicts their geometry the way a handle change does.
    /// </summary>
    public EdgeAttachment EdgeAttachment
    {
        get => _edgeAttachment;
        set
        {
            if (_edgeAttachment == value)
                return;
            _edgeAttachment = value;
            Owner?.OnNodeShapeChanged(this);
        }
    }
```

- [ ] **Step 4: Add the graph-side notification** in `NodeGraph.cs`, directly below `OnNodeRestyled`:

```csharp
    /// <summary>
    /// A change that moves the node's perimeter or how edges meet it. Both the host's chrome and
    /// every incident edge's cached route depend on it.
    /// </summary>
    internal void OnNodeShapeChanged(GraphNode node)
    {
        InvalidateEdgeGeometryFor(node);
        OnNodeRestyled(node);
    }
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphShapeModelTests"`
Expected: 9 passed.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/GraphNode.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs tests/Darkraise.Tests/Win32UI/NodeGraphShapeModelTests.cs
git commit -m "feat(nodegraph): add shape properties to GraphNode"
```

---
### Task 3: Geometry contract, registry and the polygon/ellipse shapes

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/Shapes/ShapeRect.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/Shapes/IShapeGeometry.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/Shapes/ShapeMath.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/Shapes/BasicShapes.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/Shapes/ShapeGeometryRegistry.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphShapeGeometryTests.cs`

**Interfaces:**
- Consumes: `GraphShape`, `LabelPlacement`, `GraphPoint`, `IPathBuilder`.
- Produces:
  ```csharp
  public readonly record struct ShapeRect(float X, float Y, float Width, float Height);
  internal interface IShapeGeometry
  {
      void Outline(IPathBuilder path, float w, float h, float cornerRadius);
      GraphPoint PerimeterToward(float w, float h, GraphPoint target);   // local space, origin top-left
      ShapeRect LabelRect(float w, float h, LabelPlacement placement);
      ShapeRect DefaultSize { get; }                                      // X/Y unused
  }
  internal static class ShapeGeometryRegistry { internal static IShapeGeometry For(GraphShape shape); }
  internal abstract class PolygonGeometry : IShapeGeometry  // vertices-driven outline + perimeter
  internal static class ShapeMath { RayToPolygon, LabelInset, LabelStrip }
  ```
  Later shapes (Tasks 4, 8, 9) subclass `PolygonGeometry` or implement `IShapeGeometry` and register in `ShapeGeometryRegistry.For`; until then the registry throws `NotSupportedException` for unregistered members.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class NodeGraphShapeGeometryTests
{
    private static readonly GraphShape[] Polygonal =
    [
        GraphShape.Rectangle, GraphShape.RoundedRectangle, GraphShape.Diamond, GraphShape.Parallelogram,
        GraphShape.Hexagon, GraphShape.Triangle,
    ];

    private static IEnumerable<GraphPoint> EightDirections(float w, float h)
    {
        var c = new GraphPoint(w / 2f, h / 2f);
        for (int i = 0; i < 8; i++)
        {
            float a = i * MathF.PI / 4f;
            yield return new GraphPoint(c.X + MathF.Cos(a) * 1000f, c.Y + MathF.Sin(a) * 1000f);
        }
    }

    [Fact]
    public void EveryPolygonalPerimeterPointLiesInsideTheBoundsAndOffCentre()
    {
        foreach (var shape in Polygonal)
        {
            var g = ShapeGeometryRegistry.For(shape);
            foreach (var target in EightDirections(120f, 60f))
            {
                var p = g.PerimeterToward(120f, 60f, target);
                Assert.InRange(p.X, -0.5f, 120.5f);
                Assert.InRange(p.Y, -0.5f, 60.5f);
                float dx = p.X - 60f, dy = p.Y - 30f;
                Assert.True(dx * dx + dy * dy > 100f, $"{shape} returned the centre");
            }
        }
    }

    [Fact]
    public void RectanglePerimeterHitsTheFacingSide()
    {
        var g = ShapeGeometryRegistry.For(GraphShape.Rectangle);
        Assert.Equal(new GraphPoint(120f, 30f), g.PerimeterToward(120f, 60f, new GraphPoint(500f, 30f)));
        Assert.Equal(new GraphPoint(60f, 0f), g.PerimeterToward(120f, 60f, new GraphPoint(60f, -500f)));
    }

    [Fact]
    public void DiamondPerimeterLiesOnItsEdgeNotTheBoundingBox()
    {
        var g = ShapeGeometryRegistry.For(GraphShape.Diamond);
        // Toward the top-right corner: the diamond edge from (60,0) to (120,30) crosses the diagonal at (90,15).
        var p = g.PerimeterToward(120f, 60f, new GraphPoint(120f, 0f));
        Assert.Equal(90f, p.X, 1);
        Assert.Equal(15f, p.Y, 1);
    }

    [Fact]
    public void EllipsePerimeterIsOnTheEllipse()
    {
        var g = ShapeGeometryRegistry.For(GraphShape.Ellipse);
        foreach (var target in EightDirections(120f, 60f))
        {
            var p = g.PerimeterToward(120f, 60f, target);
            float nx = (p.X - 60f) / 60f, ny = (p.Y - 30f) / 30f;
            Assert.Equal(1f, nx * nx + ny * ny, 2);
        }
    }

    [Fact]
    public void ATargetAtTheCentreReturnsTheRightSide()
    {
        var g = ShapeGeometryRegistry.For(GraphShape.Rectangle);
        Assert.Equal(new GraphPoint(120f, 30f), g.PerimeterToward(120f, 60f, new GraphPoint(60f, 30f)));
    }

    [Fact]
    public void LabelRectsFollowPlacement()
    {
        var g = ShapeGeometryRegistry.For(GraphShape.Rectangle);
        var inside = g.LabelRect(120f, 60f, LabelPlacement.Inside);
        var below = g.LabelRect(120f, 60f, LabelPlacement.Below);
        var above = g.LabelRect(120f, 60f, LabelPlacement.Above);

        Assert.True(inside.X > 0f && inside.Y > 0f && inside.X + inside.Width < 120f && inside.Y + inside.Height < 60f);
        Assert.True(below.Y >= 60f);
        Assert.True(above.Y + above.Height <= 0f);
    }

    [Fact]
    public void OutlinesEmitAClosedFigure()
    {
        foreach (var shape in Polygonal)
        {
            var path = new CountingPath();
            ShapeGeometryRegistry.For(shape).Outline(path, 120f, 60f, 6f);
            Assert.True(path.Points >= 3, $"{shape} emitted {path.Points} points");
            Assert.True(path.Closed, $"{shape} did not close");
        }
    }

    internal sealed class CountingPath : Darkraise.Win32UI.Graphics.IPathBuilder
    {
        public int Points;
        public bool Closed;
        public void MoveTo(float x, float y) => Points++;
        public void LineTo(float x, float y) => Points++;
        public void ArcTo(float x, float y, float w, float h, float startAngle, float sweepAngle) => Points++;
        public void BezierTo(float cx1, float cy1, float cx2, float cy2, float x, float y) => Points++;
        public void AddLine(float x1, float y1, float x2, float y2) => Points += 2;
        public void AddArc(float x, float y, float w, float h, float startAngle, float sweepAngle) => Points++;
        public void AddEllipse(float x, float y, float w, float h) { Points += 4; Closed = true; }
        public void AddBezier(float x1, float y1, float cx1, float cy1, float cx2, float cy2, float x2, float y2) => Points += 2;
        public void CloseFigure() => Closed = true;
        public void StartFigure() { }
        public void Dispose() { }
    }
}
```

If `IPathBuilder` declares members beyond those listed (check `src/Darkraise.Win32UI/Graphics/IPathBuilder.cs`), add trivial implementations to `CountingPath` so it compiles.

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphShapeGeometryTests"`
Expected: build error — `ShapeGeometryRegistry` does not exist.

- [ ] **Step 3: Write the contract and maths**

`Shapes/ShapeRect.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>A float rectangle in a node's local space. <see cref="Darkraise.Win32UI.Layout.Rectangle"/> is integer, and shape geometry is not.</summary>
public readonly record struct ShapeRect(float X, float Y, float Width, float Height)
{
    public float CenterX => X + Width / 2f;

    public float CenterY => Y + Height / 2f;
}
```

`Shapes/IShapeGeometry.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// One shape's geometry in local space (origin at the node's top-left, size <c>w</c> × <c>h</c>).
/// Three questions: what to fill and stroke, where an edge meets the outline when aimed at a
/// point, and where the label goes. Implementations are stateless singletons.
/// </summary>
internal interface IShapeGeometry
{
    /// <summary>Append the closed outline. <paramref name="cornerRadius"/> is honoured only by shapes with corners.</summary>
    void Outline(IPathBuilder path, float w, float h, float cornerRadius);

    /// <summary>The outline point on the ray from the shape's centre toward <paramref name="target"/>.
    /// A target at the centre aims right, so a degenerate edge still has an endpoint.</summary>
    GraphPoint PerimeterToward(float w, float h, GraphPoint target);

    ShapeRect LabelRect(float w, float h, LabelPlacement placement);

    /// <summary>Size a node of this shape takes when it has no explicit one. Only Width/Height are read.</summary>
    ShapeRect DefaultSize { get; }
}
```

`Shapes/ShapeMath.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Theming;

internal static class ShapeMath
{
    [ThemeExempt("label geometry in graph units, not themed chrome")]
    internal const float LabelPad = 6f;

    [ThemeExempt("label geometry in graph units, not themed chrome")]
    internal const float LabelStripHeight = 18f;

    [ThemeExempt("label geometry in graph units, not themed chrome")]
    internal const float LabelStripGap = 4f;

    /// <summary>
    /// The farthest point where the ray from <paramref name="centre"/> toward <paramref name="target"/>
    /// crosses the closed polygon. Farthest, not nearest, so a concave outline (a cloud's lobes)
    /// attaches on its outer skin. A ray that crosses nothing — a degenerate polygon — returns the
    /// centre itself.
    /// </summary>
    internal static GraphPoint RayToPolygon(GraphPoint centre, GraphPoint target, ReadOnlySpan<GraphPoint> vertices)
    {
        float dx = target.X - centre.X;
        float dy = target.Y - centre.Y;
        if (dx * dx + dy * dy < 0.0001f)
        {
            dx = 1f;
            dy = 0f;
        }

        float bestT = -1f;
        for (int i = 0; i < vertices.Length; i++)
        {
            var a = vertices[i];
            var b = vertices[(i + 1) % vertices.Length];
            float ex = b.X - a.X;
            float ey = b.Y - a.Y;
            float denominator = dx * ey - dy * ex;
            if (MathF.Abs(denominator) < 1e-6f)
                continue;

            float t = ((a.X - centre.X) * ey - (a.Y - centre.Y) * ex) / denominator;
            float u = ((a.X - centre.X) * dy - (a.Y - centre.Y) * dx) / denominator;
            if (t >= 0f && u >= 0f && u <= 1f && t > bestT)
                bestT = t;
        }

        return bestT < 0f ? centre : new GraphPoint(centre.X + dx * bestT, centre.Y + dy * bestT);
    }

    internal static ShapeRect LabelInset(float w, float h, float insetX, float insetY) =>
        new(insetX, insetY, MathF.Max(0f, w - insetX * 2f), MathF.Max(0f, h - insetY * 2f));

    internal static ShapeRect LabelStrip(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Above
            ? new ShapeRect(0f, -LabelStripGap - LabelStripHeight, w, LabelStripHeight)
            : new ShapeRect(0f, h + LabelStripGap, w, LabelStripHeight);
}
```

- [ ] **Step 4: Write the polygon family**

`Shapes/BasicShapes.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// A shape whose outline is a closed polygon. Subclasses supply the vertices; the outline, the
/// perimeter intersection and the inside label rect all derive from them, so a new polygonal
/// shape is one method.
/// </summary>
internal abstract class PolygonGeometry : IShapeGeometry
{
    public abstract ShapeRect DefaultSize { get; }

    /// <summary>Vertices in paint order, closed implicitly.</summary>
    internal abstract GraphPoint[] Vertices(float w, float h);

    public virtual void Outline(IPathBuilder path, float w, float h, float cornerRadius)
    {
        var v = Vertices(w, h);
        path.MoveTo(v[0].X, v[0].Y);
        for (int i = 1; i < v.Length; i++)
            path.LineTo(v[i].X, v[i].Y);
        path.CloseFigure();
    }

    public GraphPoint PerimeterToward(float w, float h, GraphPoint target) =>
        ShapeMath.RayToPolygon(new GraphPoint(w / 2f, h / 2f), target, Vertices(w, h));

    public virtual ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? ShapeMath.LabelInset(w, h, ShapeMath.LabelPad, ShapeMath.LabelPad)
            : ShapeMath.LabelStrip(w, h, placement);
}

internal sealed class RectangleGeometry : PolygonGeometry
{
    internal static RectangleGeometry Instance { get; } = new();

    public override ShapeRect DefaultSize => new(0f, 0f, 120f, 60f);

    internal override GraphPoint[] Vertices(float w, float h) =>
        [new(0f, 0f), new(w, 0f), new(w, h), new(0f, h)];
}

internal sealed class RoundedRectangleGeometry : PolygonGeometry
{
    internal static RoundedRectangleGeometry Instance { get; } = new();

    public override ShapeRect DefaultSize => new(0f, 0f, 120f, 60f);

    internal override GraphPoint[] Vertices(float w, float h) =>
        [new(0f, 0f), new(w, 0f), new(w, h), new(0f, h)];

    /// <summary>Rounded corners via quarter arcs; the perimeter still uses the rectangle, which
    /// is within the corner radius of the true outline and never visible under an arrowhead.</summary>
    public override void Outline(IPathBuilder path, float w, float h, float cornerRadius)
    {
        float r = MathF.Min(cornerRadius, MathF.Min(w, h) / 2f);
        if (r <= 0f)
        {
            base.Outline(path, w, h, cornerRadius);
            return;
        }

        path.MoveTo(r, 0f);
        path.LineTo(w - r, 0f);
        path.ArcTo(w - 2f * r, 0f, 2f * r, 2f * r, 270f, 90f);
        path.LineTo(w, h - r);
        path.ArcTo(w - 2f * r, h - 2f * r, 2f * r, 2f * r, 0f, 90f);
        path.LineTo(r, h);
        path.ArcTo(0f, h - 2f * r, 2f * r, 2f * r, 90f, 90f);
        path.LineTo(0f, r);
        path.ArcTo(0f, 0f, 2f * r, 2f * r, 180f, 90f);
        path.CloseFigure();
    }
}

internal sealed class DiamondGeometry : PolygonGeometry
{
    internal static DiamondGeometry Instance { get; } = new();

    public override ShapeRect DefaultSize => new(0f, 0f, 120f, 80f);

    internal override GraphPoint[] Vertices(float w, float h) =>
        [new(w / 2f, 0f), new(w, h / 2f), new(w / 2f, h), new(0f, h / 2f)];

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? ShapeMath.LabelInset(w, h, w / 4f, h / 4f)
            : ShapeMath.LabelStrip(w, h, placement);
}

internal sealed class ParallelogramGeometry : PolygonGeometry
{
    internal static ParallelogramGeometry Instance { get; } = new();

    public override ShapeRect DefaultSize => new(0f, 0f, 140f, 60f);

    internal override GraphPoint[] Vertices(float w, float h)
    {
        float skew = MathF.Min(w * 0.2f, h * 0.5f);
        return [new(skew, 0f), new(w, 0f), new(w - skew, h), new(0f, h)];
    }

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? ShapeMath.LabelInset(w, h, MathF.Min(w * 0.2f, h * 0.5f), ShapeMath.LabelPad)
            : ShapeMath.LabelStrip(w, h, placement);
}

internal sealed class HexagonGeometry : PolygonGeometry
{
    internal static HexagonGeometry Instance { get; } = new();

    public override ShapeRect DefaultSize => new(0f, 0f, 140f, 60f);

    internal override GraphPoint[] Vertices(float w, float h)
    {
        float inset = MathF.Min(w * 0.2f, h * 0.5f);
        return [new(inset, 0f), new(w - inset, 0f), new(w, h / 2f), new(w - inset, h), new(inset, h), new(0f, h / 2f)];
    }

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? ShapeMath.LabelInset(w, h, MathF.Min(w * 0.2f, h * 0.5f), ShapeMath.LabelPad)
            : ShapeMath.LabelStrip(w, h, placement);
}

internal sealed class TriangleGeometry : PolygonGeometry
{
    internal static TriangleGeometry Instance { get; } = new();

    public override ShapeRect DefaultSize => new(0f, 0f, 100f, 80f);

    internal override GraphPoint[] Vertices(float w, float h) =>
        [new(w / 2f, 0f), new(w, h), new(0f, h)];

    /// <summary>The lower half is the only part wide enough for text.</summary>
    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? new ShapeRect(w / 4f, h / 2f, w / 2f, h / 2f - ShapeMath.LabelPad)
            : ShapeMath.LabelStrip(w, h, placement);
}

internal sealed class EllipseGeometry : IShapeGeometry
{
    internal static EllipseGeometry Instance { get; } = new();

    public ShapeRect DefaultSize => new(0f, 0f, 120f, 70f);

    public void Outline(IPathBuilder path, float w, float h, float cornerRadius) => path.AddEllipse(0f, 0f, w, h);

    /// <summary>Analytic: scale to the unit circle, normalise the direction, scale back.</summary>
    public GraphPoint PerimeterToward(float w, float h, GraphPoint target)
    {
        float cx = w / 2f, cy = h / 2f;
        float dx = (target.X - cx) / MathF.Max(cx, 0.001f);
        float dy = (target.Y - cy) / MathF.Max(cy, 0.001f);
        float length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 0.0001f)
            return new GraphPoint(w, cy);

        return new GraphPoint(cx + dx / length * cx, cy + dy / length * cy);
    }

    /// <summary>The inscribed rectangle of an ellipse is w/√2 × h/√2; padded slightly.</summary>
    public ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? ShapeMath.LabelInset(w, h, w * 0.15f, h * 0.15f)
            : ShapeMath.LabelStrip(w, h, placement);
}
```

- [ ] **Step 5: Write the registry**

`Shapes/ShapeGeometryRegistry.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>Maps every <see cref="GraphShape"/> to its stateless geometry. Later tasks add members;
/// an unmapped one throws rather than silently painting a rectangle.</summary>
internal static class ShapeGeometryRegistry
{
    internal static IShapeGeometry For(GraphShape shape) =>
        shape switch
        {
            GraphShape.Rectangle => RectangleGeometry.Instance,
            GraphShape.RoundedRectangle => RoundedRectangleGeometry.Instance,
            GraphShape.Ellipse => EllipseGeometry.Instance,
            GraphShape.Diamond => DiamondGeometry.Instance,
            GraphShape.Parallelogram => ParallelogramGeometry.Instance,
            GraphShape.Hexagon => HexagonGeometry.Instance,
            GraphShape.Triangle => TriangleGeometry.Instance,
            _ => throw new NotSupportedException($"No geometry is registered for {shape}."),
        };
}
```

- [ ] **Step 6: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphShapeGeometryTests"`
Expected: 7 passed.

- [ ] **Step 7: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/Shapes tests/Darkraise.Tests/Win32UI/NodeGraphShapeGeometryTests.cs
git commit -m "feat(nodegraph): add shape geometry contract and polygons"
```

---

### Task 4: Cylinder, document, cloud, text and sticky note

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/Shapes/CurvedShapes.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/Shapes/ShapeGeometryRegistry.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphShapeGeometryTests.cs`

**Interfaces:**
- Consumes: `PolygonGeometry`, `ShapeMath`, `IShapeGeometry` from Task 3.
- Produces: `CylinderGeometry`, `DocumentGeometry`, `CloudGeometry`, `TextGeometry`, `StickyNoteGeometry` registered for `GraphShape.Cylinder/Document/Cloud/Text/StickyNote`. Sticky note and text are rectangles geometrically; their distinct painting is Task 5's.

**Implementer:** dcc-superpower-companions:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Add the failing tests**

```csharp
    private static readonly GraphShape[] Curved =
    [
        GraphShape.Cylinder, GraphShape.Document, GraphShape.Cloud, GraphShape.Text, GraphShape.StickyNote,
    ];

    [Fact]
    public void EveryCurvedPerimeterPointLiesInsideTheBoundsAndOffCentre()
    {
        foreach (var shape in Curved)
        {
            var g = ShapeGeometryRegistry.For(shape);
            foreach (var target in EightDirections(120f, 80f))
            {
                var p = g.PerimeterToward(120f, 80f, target);
                Assert.InRange(p.X, -0.5f, 120.5f);
                Assert.InRange(p.Y, -0.5f, 80.5f);
                float dx = p.X - 60f, dy = p.Y - 40f;
                Assert.True(dx * dx + dy * dy > 100f, $"{shape} returned the centre");
            }
        }
    }

    [Fact]
    public void ACloudIsNarrowerThanItsBoxBetweenLobes()
    {
        var g = ShapeGeometryRegistry.For(GraphShape.Cloud);
        var lobe = g.PerimeterToward(120f, 80f, new GraphPoint(1000f, 40f));
        var between = g.PerimeterToward(120f, 80f, new GraphPoint(60f + 1000f * MathF.Cos(0.5f), 40f + 1000f * MathF.Sin(0.5f)));
        float lobeR = MathF.Sqrt((lobe.X - 60f) * (lobe.X - 60f) + (lobe.Y - 40f) * (lobe.Y - 40f));
        float betweenR = MathF.Sqrt((between.X - 60f) * (between.X - 60f) + (between.Y - 40f) * (between.Y - 40f));
        Assert.True(betweenR < lobeR, "the cloud outline should dip between lobes");
    }

    [Fact]
    public void CylinderTopIsCurvedButSidesAreStraight()
    {
        var g = ShapeGeometryRegistry.For(GraphShape.Cylinder);
        Assert.Equal(120f, g.PerimeterToward(120f, 80f, new GraphPoint(1000f, 40f)).X, 1);
        Assert.True(g.PerimeterToward(120f, 80f, new GraphPoint(60f, -1000f)).Y < 1f);
    }
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphShapeGeometryTests"`
Expected: `NotSupportedException` for `Cylinder`.

- [ ] **Step 3: Write the shapes**

`Shapes/CurvedShapes.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// A database cylinder: a rectangle whose top is a full ellipse and whose bottom is the lower
/// half of one. The perimeter polygon samples both curves so an edge aimed at the top lands on
/// the cap, not on the bounding box.
/// </summary>
internal sealed class CylinderGeometry : PolygonGeometry
{
    internal static CylinderGeometry Instance { get; } = new();

    private const int CapSamples = 12;

    public override ShapeRect DefaultSize => new(0f, 0f, 100f, 90f);

    private static float CapHeight(float h) => MathF.Min(h * 0.2f, 24f);

    internal override GraphPoint[] Vertices(float w, float h)
    {
        float cap = CapHeight(h);
        var v = new List<GraphPoint>();
        // Top cap, left to right over the upper half of the ellipse.
        for (int i = 0; i <= CapSamples; i++)
        {
            float a = MathF.PI + MathF.PI * i / CapSamples;
            v.Add(new GraphPoint(w / 2f + MathF.Cos(a) * w / 2f, cap / 2f + MathF.Sin(a) * cap / 2f));
        }
        // Bottom cap, right to left over the lower half.
        for (int i = 0; i <= CapSamples; i++)
        {
            float a = MathF.PI * i / CapSamples;
            v.Add(new GraphPoint(w / 2f + MathF.Cos(a) * w / 2f, h - cap / 2f + MathF.Sin(a) * cap / 2f));
        }
        return v.ToArray();
    }

    public override void Outline(IPathBuilder path, float w, float h, float cornerRadius)
    {
        float cap = CapHeight(h);
        path.MoveTo(0f, cap / 2f);
        path.LineTo(0f, h - cap / 2f);
        path.ArcTo(0f, h - cap, w, cap, 180f, -180f);
        path.LineTo(w, cap / 2f);
        path.ArcTo(0f, 0f, w, cap, 0f, -180f);
        path.CloseFigure();
        // The visible rim of the top cap.
        path.StartFigure();
        path.AddArc(0f, 0f, w, cap, 0f, 180f);
    }

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? new ShapeRect(ShapeMath.LabelPad, CapHeight(h), w - ShapeMath.LabelPad * 2f, h - CapHeight(h) * 1.5f)
            : ShapeMath.LabelStrip(w, h, placement);
}

/// <summary>A document: a rectangle whose bottom edge is a wave.</summary>
internal sealed class DocumentGeometry : PolygonGeometry
{
    internal static DocumentGeometry Instance { get; } = new();

    private const int WaveSamples = 16;

    public override ShapeRect DefaultSize => new(0f, 0f, 120f, 80f);

    private static float WaveHeight(float h) => MathF.Min(h * 0.15f, 16f);

    internal override GraphPoint[] Vertices(float w, float h)
    {
        float wave = WaveHeight(h);
        var v = new List<GraphPoint> { new(0f, 0f), new(w, 0f) };
        for (int i = 0; i <= WaveSamples; i++)
        {
            float t = i / (float)WaveSamples;
            v.Add(new GraphPoint(w - t * w, h - wave / 2f + MathF.Sin(t * MathF.PI * 2f) * wave / 2f));
        }
        return v.ToArray();
    }

    public override void Outline(IPathBuilder path, float w, float h, float cornerRadius)
    {
        float wave = WaveHeight(h);
        path.MoveTo(0f, 0f);
        path.LineTo(w, 0f);
        path.LineTo(w, h - wave / 2f);
        path.BezierTo(w * 0.75f, h - wave * 1.5f, w * 0.25f, h + wave / 2f, 0f, h - wave / 2f);
        path.CloseFigure();
    }

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? ShapeMath.LabelInset(w, h - WaveHeight(h), ShapeMath.LabelPad, ShapeMath.LabelPad)
            : ShapeMath.LabelStrip(w, h, placement);
}

/// <summary>
/// A cloud as a lobed closed curve: the radius around the centre is modulated by a cosine, so the
/// outline has six bumps and dips between them. One parametric form serves both the outline and
/// the perimeter, so what the edge attaches to is exactly what is painted.
/// </summary>
internal sealed class CloudGeometry : PolygonGeometry
{
    internal static CloudGeometry Instance { get; } = new();

    private const int Samples = 72;

    private const int Lobes = 6;

    public override ShapeRect DefaultSize => new(0f, 0f, 140f, 90f);

    internal override GraphPoint[] Vertices(float w, float h)
    {
        var v = new GraphPoint[Samples];
        for (int i = 0; i < Samples; i++)
        {
            float a = MathF.PI * 2f * i / Samples;
            float bump = 0.82f + 0.18f * MathF.Abs(MathF.Cos(a * Lobes / 2f));
            v[i] = new GraphPoint(w / 2f + MathF.Cos(a) * w / 2f * bump, h / 2f + MathF.Sin(a) * h / 2f * bump);
        }
        return v;
    }

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? ShapeMath.LabelInset(w, h, w * 0.2f, h * 0.25f)
            : ShapeMath.LabelStrip(w, h, placement);
}

/// <summary>Text-only: a rectangle geometrically; <c>ShapeContent</c> paints neither fill nor stroke for it.</summary>
internal sealed class TextGeometry : PolygonGeometry
{
    internal static TextGeometry Instance { get; } = new();

    public override ShapeRect DefaultSize => new(0f, 0f, 120f, 32f);

    internal override GraphPoint[] Vertices(float w, float h) =>
        [new(0f, 0f), new(w, 0f), new(w, h), new(0f, h)];
}

/// <summary>A sticky note: a rectangle with a folded bottom-right corner.</summary>
internal sealed class StickyNoteGeometry : PolygonGeometry
{
    internal static StickyNoteGeometry Instance { get; } = new();

    internal const float Fold = 14f;

    public override ShapeRect DefaultSize => new(0f, 0f, 160f, 120f);

    internal override GraphPoint[] Vertices(float w, float h) =>
        [new(0f, 0f), new(w, 0f), new(w, h - Fold), new(w - Fold, h), new(0f, h)];

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? ShapeMath.LabelInset(w, h, ShapeMath.LabelPad * 1.5f, ShapeMath.LabelPad * 1.5f)
            : ShapeMath.LabelStrip(w, h, placement);
}
```

- [ ] **Step 4: Register them** — add to the switch in `ShapeGeometryRegistry.For`, before the default arm:

```csharp
            GraphShape.Cylinder => CylinderGeometry.Instance,
            GraphShape.Document => DocumentGeometry.Instance,
            GraphShape.Cloud => CloudGeometry.Instance,
            GraphShape.Text => TextGeometry.Instance,
            GraphShape.StickyNote => StickyNoteGeometry.Instance,
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphShapeGeometryTests"`
Expected: 10 passed.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/Shapes tests/Darkraise.Tests/Win32UI/NodeGraphShapeGeometryTests.cs
git commit -m "feat(nodegraph): add curved and note shape geometries"
```

---

### Task 5: ShapeContent and the "shape" node type

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/ShapeContent.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs` (`RegisterBuiltInNodeTypes`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeHost.cs` (`ComputeBoxStyle`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphShapeContentTests.cs`

**Interfaces:**
- Consumes: `ShapeGeometryRegistry.For`, `GraphNodeStyle`, `GraphDashStyles.Resolve`, `IconPainter` (internal), `IDrawingContext.CreatePath/FillPath/StrokePath/DrawText/MeasureText`.
- Produces: `internal sealed class ShapeContent : Control` with `internal static ShapeContent For(GraphNode node)`; the `"shape"` node type registered with no default handles; `GraphNodeHost` paints no background or border for a node whose `Shape` is set and does not clip its children (so `Below`/`Above` labels show). `ShapeContent.PaintDecorations(ctx, ...)` is the extension point Tasks 8–10 fill in through `partial`.

**Implementer:** dcc-superpower-companions:impl-opus-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphShapeContentTests
{
    public NodeGraphShapeContentTests() => ThemeManager.Initialize();

    private static (NodeGraph Graph, GraphNode Node) ShapeNode(GraphShape shape, float? width = 120f, float? height = 60f)
    {
        var graph = new NodeGraph { Width = 800, Height = 600, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        var node = new GraphNode
        {
            Id = "s",
            Type = "shape",
            Shape = shape,
            Label = "Hello",
            X = 100f,
            Y = 100f,
            Width = width,
            Height = height,
        };
        graph.Nodes.Add(node);
        return (graph, node);
    }

    [Fact]
    public void AShapeNodePaintsAFillAndAStrokeOfItsOutline()
    {
        var (graph, _) = ShapeNode(GraphShape.Diamond);
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Contains(ctx.Rects, r => r.Op == "FillPath" && r.W > 100f);
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath" && r.W > 100f);
        Assert.Contains(ctx.Texts, t => t.Text == "Hello");
    }

    [Fact]
    public void AShapeNodeHostPaintsNoCardChrome()
    {
        var (graph, _) = ShapeNode(GraphShape.Ellipse);
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        // The host's rounded card would be a FillRoundedRect of the node's exact size.
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect" && MathF.Abs(r.W - 120f) < 0.5f && MathF.Abs(r.H - 60f) < 0.5f);
    }

    [Fact]
    public void ATextShapePaintsOnlyItsLabel()
    {
        var (graph, _) = ShapeNode(GraphShape.Text);
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.DoesNotContain(ctx.Rects, r => r.Op is "FillPath" or "StrokePath");
        Assert.Contains(ctx.Texts, t => t.Text == "Hello");
    }

    [Fact]
    public void AnUnsizedShapeNodeTakesItsGeometryDefault()
    {
        var (_, node) = ShapeNode(GraphShape.Cylinder, null, null);
        Assert.Equal(100f, node.MeasuredWidth);
        Assert.Equal(90f, node.MeasuredHeight);
    }

    [Fact]
    public void ASelectedShapePaintsAnAccentOutline()
    {
        var (graph, node) = ShapeNode(GraphShape.Rectangle);
        graph.SelectNode(node);
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath" && r.Color == ThemeManager.Current.Primary.Base);
    }

    [Fact]
    public void ABelowLabelIsPaintedUnderTheShape()
    {
        var (graph, node) = ShapeNode(GraphShape.Rectangle);
        node.Style.LabelPlacement = LabelPlacement.Below;
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        var text = Assert.Single(ctx.Texts, t => t.Text == "Hello");
        Assert.True(text.Y >= 160f, $"label at y={text.Y} should be below the 100..160 box");
    }

    [Fact]
    public void AStyledFillIsUsedVerbatim()
    {
        var (graph, node) = ShapeNode(GraphShape.Hexagon);
        node.Style.Fill = new Color(200, 10, 10);
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Contains(ctx.Rects, r => r.Op == "FillPath" && r.Color == new Color(200, 10, 10));
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphShapeContentTests"`
Expected: the node falls back to the `"default"` label card (`"shape"` is unregistered), so `FillPath` is absent and the first test fails; `AnUnsizedShapeNodeTakesItsGeometryDefault` fails on the measured size.

- [ ] **Step 3: Write `ShapeContent`**

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The content control of a <c>"shape"</c> node. Paints the geometry's outline with the node's
/// resolved style, then the shape-specific decorations, then the label. Passive: the host owns
/// hit-testing, selection and drag, so this control must not claim the pointer.
/// <para/>
/// Selection is painted here rather than by the host's card border, because a diamond or a circle
/// selected with a rectangular border reads as a different, larger object.
/// </summary>
internal sealed partial class ShapeContent : Control
{
    [ThemeExempt("outline geometry in graph units, not themed chrome")]
    private const float DefaultStrokeWidth = 1.5f;

    [ThemeExempt("outline geometry in graph units, not themed chrome")]
    private const float SelectionStrokeWidth = 2f;

    private readonly GraphNode _node;

    private ShapeContent(GraphNode node)
    {
        _node = node;
        IsHitTestVisible = false;
        IsVisualNode = true;
    }

    internal static ShapeContent For(GraphNode node) => new(node);

    private IShapeGeometry Geometry => ShapeGeometryRegistry.For(_node.Shape ?? GraphShape.Rectangle);

    public override Size MeasureOverride(Size available)
    {
        var size = Geometry.DefaultSize;
        return new Size((int)MathF.Round(size.Width), (int)MathF.Round(size.Height));
    }

    /// <summary>Everything a paint pass needs from the style, with theme fallbacks applied once.</summary>
    internal readonly record struct ResolvedStyle(
        Color Fill,
        Color Stroke,
        float StrokeWidth,
        DashStyle Dash,
        float CornerRadius,
        Color TextColor,
        float FontSize
    );

    internal ResolvedStyle Resolve()
    {
        var style = _node.Style;
        return new ResolvedStyle(
            style.Fill ?? Tokens.Surface2,
            style.Stroke ?? Tokens.Border,
            style.StrokeWidth ?? DefaultStrokeWidth,
            GraphDashStyles.Resolve(style.Dash, style.CustomDash),
            style.CornerRadius ?? Tokens.RadiusMd,
            style.TextColor ?? Tokens.Foreground,
            style.FontSize ?? Tokens.FontSizeBody
        );
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle area)
    {
        float w = area.Width;
        float h = area.Height;
        var geometry = Geometry;
        var style = Resolve();
        bool paintsOutline = _node.Shape != GraphShape.Text;

        if (paintsOutline)
        {
            using var outline = ctx.CreatePath();
            geometry.Outline(outline, w, h, style.CornerRadius);
            ctx.FillPath(outline, style.Fill);
            if (style.Dash.Equals(DashStyle.Solid))
                ctx.StrokePath(outline, style.Stroke, style.StrokeWidth);
            else
                ctx.StrokePath(outline, style.Stroke, style.StrokeWidth, style.Dash);

            if (_node.Selected)
                ctx.StrokePath(outline, Tokens.Primary.Base, SelectionStrokeWidth);
        }

        PaintDecorations(ctx, geometry, w, h, style);
        PaintLabel(ctx, geometry, w, h, style);
    }

    /// <summary>Shape-specific extras — compartments, folded corners, BPMN glyphs. The basic set
    /// has only the sticky note's fold; later shape families extend this in their own partial.</summary>
    private void PaintDecorations(IDrawingContext ctx, IShapeGeometry geometry, float w, float h, ResolvedStyle style)
    {
        if (_node.Shape == GraphShape.StickyNote)
        {
            float f = StickyNoteGeometry.Fold;
            using var fold = ctx.CreatePath();
            fold.MoveTo(w - f, h);
            fold.LineTo(w - f, h - f);
            fold.LineTo(w, h - f);
            ctx.StrokePath(fold, style.Stroke, style.StrokeWidth);
        }

        PaintFamilyDecorations(ctx, geometry, w, h, style);
    }

    /// <summary>Implemented by the UML and BPMN partials; empty until they exist.</summary>
    partial void PaintFamilyDecorations(IDrawingContext ctx, IShapeGeometry geometry, float w, float h, ResolvedStyle style);

    private void PaintLabel(IDrawingContext ctx, IShapeGeometry geometry, float w, float h, ResolvedStyle style)
    {
        string label = _node.Label ?? "";
        if (label.Length == 0)
            return;

        var rect = geometry.LabelRect(w, h, _node.Style.LabelPlacement);
        var (textW, textH) = ctx.MeasureText(label, Tokens.FontFamily, style.FontSize, 0);
        string shown = textW <= rect.Width ? label : Elide(ctx, label, rect.Width, style.FontSize);
        var (shownW, _) = ctx.MeasureText(shown, Tokens.FontFamily, style.FontSize, 0);
        float x = rect.X + (rect.Width - shownW) / 2f;
        float y = rect.Y + (rect.Height - textH) / 2f;
        ctx.DrawText(shown, Tokens.FontFamily, style.FontSize, 0, style.TextColor, x, y, shownW + 1f, textH + 1f);
    }

    private static string Elide(IDrawingContext ctx, string text, float room, float fontSize)
    {
        var family = ThemeManager.Current.FontFamily;
        for (int len = text.Length - 1; len > 0; len--)
        {
            string candidate = string.Concat(text.AsSpan(0, len), "…");
            var (cw, _) = ctx.MeasureText(candidate, family, fontSize, 0);
            if (cw <= room)
                return candidate;
        }

        return "…";
    }
}
```

If `Control` exposes `Tokens` only as an instance member (it does: `protected ThemeTokens Tokens => ThemeManager.Current;` at `Control.cs:1530`), the static `Elide` reads `ThemeManager.Current.FontFamily` as written.

- [ ] **Step 4: Register the type and suppress host chrome**

In `NodeGraph.RegisterBuiltInNodeTypes`, after the `"output"` registration:

```csharp
        // No default handles: a shape node normally attaches edges on its perimeter (Task 6), and a
        // host that wants fixed ports adds them explicitly.
        RegisterNodeType("shape", ShapeContent.For);
```

In `GraphNodeHost.ComputeBoxStyle`, at the top of the method:

```csharp
        // A shape paints its own outline and its own selection ring; the card chrome would frame
        // a circle with a rectangle. Children are left unclipped so a Below/Above label shows.
        if (Node.Shape is not null)
            return new() { ClipChildren = false };
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphShapeContentTests"`
Expected: 7 passed. If `AShapeNodeHostPaintsNoCardChrome` still sees a fill, check whether `BoxStyle` with a null `Background` paints nothing (`Graphics/BoxStyle.cs:10` declares it nullable); if the renderer paints a default, set `Background = Color.Transparent` explicitly instead.

- [ ] **Step 6: Run the whole NodeGraph suite** to prove custom-content nodes are untouched

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraph"`
Expected: all pass.

- [ ] **Step 7: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/ShapeContent.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeHost.cs tests/Darkraise.Tests/Win32UI/NodeGraphShapeContentTests.cs
git commit -m "feat(nodegraph): add the shape node type and content"
```

---
### Task 6: Perimeter-attached edge endpoints

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Perimeter.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs` (`PathFor`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Reconnect.cs` (`ReconnectHit`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphPerimeterTests.cs`

**Interfaces:**
- Consumes: `GraphNode.EdgeAttachment`, `GraphNode.Shape`, `ShapeGeometryRegistry.For(...).PerimeterToward`, `HandlePosition`, `ResolveSourceHandle/ResolveTargetHandle`.
- Produces:
  ```csharp
  internal (GraphPoint Point, HandleSide Side)? EndpointFor(GraphEdge edge, bool atEnd);   // null when the end cannot resolve
  internal static HandleSide SideFromNormal(float nx, float ny);
  internal GraphPoint NodeCentre(GraphNode node);
  ```
  `PathFor` builds its `EdgeRouteContext` from `EndpointFor` for both ends; `ReconnectHit` tests `EndpointFor(...).Point` instead of `HandlePosition`. Task 13 extends `EndpointFor` to aim at the first/last waypoint.

**Implementer:** dcc-superpower-companions:impl-opus-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphPerimeterTests
{
    public NodeGraphPerimeterTests() => ThemeManager.Initialize();

    private static NodeGraph Graph()
    {
        var graph = new NodeGraph { Width = 800, Height = 600, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        return graph;
    }

    private static GraphNode Shape(string id, GraphShape shape, float x, float y) =>
        new()
        {
            Id = id,
            Type = "shape",
            Shape = shape,
            EdgeAttachment = EdgeAttachment.Perimeter,
            X = x,
            Y = y,
            Width = 100f,
            Height = 60f,
        };

    [Fact]
    public void APerimeterEdgeStartsOnTheSourceOutlineFacingTheTarget()
    {
        var graph = Graph();
        graph.Nodes.Add(Shape("a", GraphShape.Ellipse, 0f, 0f));
        graph.Nodes.Add(Shape("b", GraphShape.Rectangle, 300f, 0f));
        graph.Edges.Add(new GraphEdge { Id = "e", SourceId = "a", TargetId = "b", Routing = GraphEdgeRouting.Straight });

        var path = graph.PathFor(graph.Edges["e"]!)!;
        var start = path.Segments[0].To;
        var end = path.Segments[1].To;

        // Ellipse a is centred at (50,30); toward b's centre (350,30) the outline is at (100,30).
        Assert.Equal(100f, start.X, 1);
        Assert.Equal(30f, start.Y, 1);
        // Rectangle b faces back with its left side.
        Assert.Equal(300f, end.X, 1);
        Assert.Equal(30f, end.Y, 1);
    }

    [Fact]
    public void APerimeterEndNeedsNoHandles()
    {
        var graph = Graph();
        graph.Nodes.Add(Shape("a", GraphShape.Diamond, 0f, 0f));
        graph.Nodes.Add(Shape("b", GraphShape.Diamond, 0f, 300f));
        graph.Edges.Add(new GraphEdge { Id = "e", SourceId = "a", TargetId = "b" });

        Assert.Empty(graph.Nodes["a"]!.Handles);
        Assert.NotNull(graph.PathFor(graph.Edges["e"]!));
    }

    [Fact]
    public void ThePerimeterSideFollowsTheOutwardNormal()
    {
        Assert.Equal(HandleSide.Right, NodeGraph.SideFromNormal(1f, 0.2f));
        Assert.Equal(HandleSide.Left, NodeGraph.SideFromNormal(-1f, 0.9f));
        Assert.Equal(HandleSide.Top, NodeGraph.SideFromNormal(0.3f, -1f));
        Assert.Equal(HandleSide.Bottom, NodeGraph.SideFromNormal(-0.5f, 1f));
    }

    [Fact]
    public void AFixedEndAndAPerimeterEndMix()
    {
        var graph = Graph();
        graph.Nodes.Add(new GraphNode { Id = "card", X = 0f, Y = 0f, Width = 100f, Height = 60f });
        graph.Nodes.Add(Shape("b", GraphShape.Ellipse, 300f, 0f));
        graph.Edges.Add(new GraphEdge { Id = "e", SourceId = "card", TargetId = "b", Routing = GraphEdgeRouting.Straight });

        var path = graph.PathFor(graph.Edges["e"]!)!;
        // The card's default "out" handle is on its right side at mid-height.
        Assert.Equal(new GraphPoint(100f, 30f), path.Segments[0].To);
        Assert.Equal(300f, path.Segments[1].To.X, 1);
    }

    [Fact]
    public void ReconnectGrabsThePerimeterEndpoint()
    {
        var graph = Graph();
        graph.Nodes.Add(Shape("a", GraphShape.Ellipse, 0f, 0f));
        graph.Nodes.Add(Shape("b", GraphShape.Rectangle, 300f, 0f));
        var edge = new GraphEdge { Id = "e", SourceId = "a", TargetId = "b", Routing = GraphEdgeRouting.Straight };
        graph.Edges.Add(edge);
        graph.SelectEdge(edge);

        var hit = graph.ReconnectTargetAt(300f, 30f);

        Assert.NotNull(hit);
        Assert.True(hit.Value.AtEnd);
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphPerimeterTests"`
Expected: build error on `SideFromNormal`; after stubbing, `APerimeterEndNeedsNoHandles` fails with a null path.

- [ ] **Step 3: Write `NodeGraph.Perimeter.cs`**

```csharp
namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    internal GraphPoint NodeCentre(GraphNode node) =>
        new(node.X + node.EffectiveWidth / 2f, node.Y + node.EffectiveHeight / 2f);

    /// <summary>
    /// The side a perimeter endpoint routes from: the outward normal's dominant axis. Ties go to
    /// the horizontal, which matches the left-to-right reading of the default handles.
    /// </summary>
    internal static HandleSide SideFromNormal(float nx, float ny) =>
        MathF.Abs(nx) >= MathF.Abs(ny)
            ? (nx >= 0f ? HandleSide.Right : HandleSide.Left)
            : (ny >= 0f ? HandleSide.Bottom : HandleSide.Top);

    /// <summary>
    /// Where an edge meets one of its nodes, and the side it leaves from. A fixed end resolves its
    /// handle as before; a perimeter end aims at the far side's point of interest — the opposite
    /// node's centre — and returns the outline point facing it. Null when the node or its handle
    /// does not resolve, which is what a caller that used to check the handle for null expects.
    /// </summary>
    internal (GraphPoint Point, HandleSide Side)? EndpointFor(GraphEdge edge, bool atEnd)
    {
        var node = Nodes[atEnd ? edge.TargetId : edge.SourceId];
        var other = Nodes[atEnd ? edge.SourceId : edge.TargetId];
        if (node is null || other is null)
            return null;

        if (node.EdgeAttachment == EdgeAttachment.Fixed)
        {
            var handle = atEnd ? ResolveTargetHandle(edge) : ResolveSourceHandle(edge);
            return handle is null ? null : (HandlePosition(node, handle), handle.Side);
        }

        var aim = AimPointFor(edge, atEnd, other);
        var centre = NodeCentre(node);
        var geometry = ShapeGeometryRegistry.For(node.Shape ?? GraphShape.Rectangle);
        var local = geometry.PerimeterToward(
            node.EffectiveWidth,
            node.EffectiveHeight,
            new GraphPoint(aim.X - node.X, aim.Y - node.Y)
        );
        var point = new GraphPoint(node.X + local.X, node.Y + local.Y);
        return (point, SideFromNormal(point.X - centre.X, point.Y - centre.Y));
    }

    /// <summary>The point a perimeter end faces. Until waypoints exist that is the other node's
    /// centre — or, when the other end is fixed, its handle, so a mixed edge stays straight.</summary>
    private GraphPoint AimPointFor(GraphEdge edge, bool atEnd, GraphNode other)
    {
        if (other.EdgeAttachment == EdgeAttachment.Fixed)
        {
            var handle = atEnd ? ResolveSourceHandle(edge) : ResolveTargetHandle(edge);
            if (handle is not null)
                return HandlePosition(other, handle);
        }

        return NodeCentre(other);
    }
}
```

- [ ] **Step 4: Route through it** — in `NodeGraph.EdgeRendering.cs`, replace the body of `PathFor` from `var sourceHandle = ResolveSourceHandle(edge);` through the `var context = new EdgeRouteContext(...)` statement with:

```csharp
        var sourceEnd = EndpointFor(edge, atEnd: false);
        var targetEnd = EndpointFor(edge, atEnd: true);
        if (sourceEnd is null || targetEnd is null)
            return null;

        var context = new EdgeRouteContext(sourceEnd.Value.Point, sourceEnd.Value.Side, targetEnd.Value.Point, targetEnd.Value.Side);
```

The `source`/`target` null check above it stays. In `NodeGraph.Reconnect.cs`, replace the body of `ReconnectHit` after the `Reconnectable`/`PathFor` guard with:

```csharp
        if (EndpointFor(edge, atEnd: true) is { } target && WithinHandleRadius(p, target.Point))
            return (edge, true);

        if (EndpointFor(edge, atEnd: false) is { } source && WithinHandleRadius(p, source.Point))
            return (edge, false);

        return null;
```

`BeginReconnect` still reads `ResolveSourceHandle`/`ResolveTargetHandle` for the pinned end; for a perimeter pinned end that returns null and the `!` would throw. Change those two lines to:

```csharp
        _connectionSourceNode = Nodes[atEnd ? edge.SourceId : edge.TargetId]!;
        _connectionSourceHandle = (atEnd ? ResolveSourceHandle(edge) : ResolveTargetHandle(edge)) ?? PerimeterGripFor(_connectionSourceNode, atEnd ? HandleKind.Source : HandleKind.Target);
```

and add to `NodeGraph.Perimeter.cs` the placeholder-free helper Task 7 completes:

```csharp
    /// <summary>A synthetic handle standing for "anywhere on the perimeter" of a perimeter node, so
    /// the connection state machine — which pins a source handle — can start from one. Task 7
    /// gives perimeter nodes their four visible grips; this is the ungripped fallback.</summary>
    internal GraphHandle PerimeterGripFor(GraphNode node, HandleKind kind) =>
        new() { Id = kind == HandleKind.Source ? "perimeter-out" : "perimeter-in", Kind = kind, Side = HandleSide.Right, Owner = node };
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphPerimeterTests|FullyQualifiedName~NodeGraphReconnect|FullyQualifiedName~NodeGraphBezier|FullyQualifiedName~NodeGraphLabel"`
Expected: all pass — the fixed-handle path must produce byte-identical routes to before.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Perimeter.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Reconnect.cs tests/Darkraise.Tests/Win32UI/NodeGraphPerimeterTests.cs
git commit -m "feat(nodegraph): attach edges on a shape's perimeter"
```

---

### Task 7: Perimeter connection grips and snapping

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Perimeter.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs` (`HandleAt`, `HandlePosition`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Connection.cs` (`FindSnapTarget`, `CompleteConnection`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeHost.cs` (`OnPaintForeground`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphPerimeterTests.cs`

**Interfaces:**
- Consumes: Task 6's `EndpointFor`, `NodeCentre`, `PerimeterGripFor`; the existing connection state machine.
- Produces: `internal IReadOnlyList<GraphHandle> PerimeterGrips(GraphNode node)` — four cached synthetic source handles `n/e/s/w`; `HandleAt` and `FindSnapTarget` consult them; `HandlePosition` places a grip id on the outline at that compass point; a connection completed onto a perimeter node writes `SourceHandleId`/`TargetHandleId` as null for the perimeter ends; the host paints the four grips only while the node is hovered or selected.

**Implementer:** dcc-superpower-companions:impl-opus-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Add the failing tests**

```csharp
    [Fact]
    public void APerimeterNodeExposesFourGrips()
    {
        var graph = Graph();
        var node = Shape("a", GraphShape.Ellipse, 0f, 0f);
        graph.Nodes.Add(node);

        var grips = graph.PerimeterGrips(node);

        Assert.Equal(4, grips.Count);
        Assert.All(grips, g => Assert.Equal(HandleKind.Source, g.Kind));
        // East grip sits on the ellipse's right extreme.
        var east = grips.Single(g => g.Id == "e");
        Assert.Equal(100f, graph.HandlePosition(node, east).X, 1);
        Assert.Equal(30f, graph.HandlePosition(node, east).Y, 1);
    }

    [Fact]
    public void AGripStartsAConnectionThatSnapsOntoAnotherPerimeterNode()
    {
        var graph = Graph();
        graph.Nodes.Add(Shape("a", GraphShape.Rectangle, 0f, 0f));
        graph.Nodes.Add(Shape("b", GraphShape.Rectangle, 300f, 0f));
        var east = graph.PerimeterGrips(graph.Nodes["a"]!).Single(g => g.Id == "e");

        graph.BeginConnectionForTests(graph.Nodes["a"]!, east, 100, 30);
        graph.OnMouseMoveForTests(340, 30);   // inside b
        Assert.NotNull(graph.ConnectionSnapTargetForTests);
        graph.OnMouseUpForTests(Darkraise.Win32UI.Core.MouseButton.Left, 340, 30);

        var edge = Assert.Single(graph.Edges);
        Assert.Equal("a", edge.SourceId);
        Assert.Equal("b", edge.TargetId);
        Assert.Null(edge.SourceHandleId);
        Assert.Null(edge.TargetHandleId);
    }

    [Fact]
    public void GripsPaintOnlyWhileHoveredOrSelected()
    {
        var graph = Graph();
        var node = Shape("a", GraphShape.Rectangle, 100f, 100f);
        graph.Nodes.Add(node);
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);
        int idle = ctx.Rects.Count(r => r.Op == "FillEllipse");

        graph.SelectNode(node);
        ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);
        int selected = ctx.Rects.Count(r => r.Op == "FillEllipse");

        Assert.Equal(idle + 4, selected);
    }
```

`OnMouseMoveForTests` / `OnMouseUpForTests` — check `NodeGraph.Interaction.cs` for the existing test seams (`OnMouseDownForTests` is at line 44; the move/up seams sit beside it). If a seam is missing, add `internal void OnMouseMoveForTests(int x, int y) => OnMouseMove(x, y);` and `internal void OnMouseUpForTests(MouseButton button, int x, int y) => OnMouseUp(button, x, y);` in that file as part of this task.

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphPerimeterTests"`
Expected: build error on `PerimeterGrips`.

- [ ] **Step 3: Add the grips** to `NodeGraph.Perimeter.cs`

```csharp
    private readonly Dictionary<string, GraphHandle[]> _perimeterGrips = [];

    /// <summary>
    /// The four compass grips a perimeter node offers for starting a connection. Synthetic and
    /// cached per node: they are not in <see cref="GraphNode.Handles"/>, so a document never
    /// carries them and a fixed-attachment node never sees them.
    /// </summary>
    internal IReadOnlyList<GraphHandle> PerimeterGrips(GraphNode node)
    {
        if (node.EdgeAttachment != EdgeAttachment.Perimeter)
            return [];

        if (!_perimeterGrips.TryGetValue(node.Id, out var grips))
        {
            grips =
            [
                new GraphHandle { Id = "n", Kind = HandleKind.Source, Side = HandleSide.Top, Owner = node },
                new GraphHandle { Id = "e", Kind = HandleKind.Source, Side = HandleSide.Right, Owner = node },
                new GraphHandle { Id = "s", Kind = HandleKind.Source, Side = HandleSide.Bottom, Owner = node },
                new GraphHandle { Id = "w", Kind = HandleKind.Source, Side = HandleSide.Left, Owner = node },
            ];
            _perimeterGrips[node.Id] = grips;
        }

        return grips;
    }

    /// <summary>Where a grip sits: the outline point in its compass direction.</summary>
    internal GraphPoint GripPosition(GraphNode node, GraphHandle grip)
    {
        float w = node.EffectiveWidth;
        float h = node.EffectiveHeight;
        var toward = grip.Side switch
        {
            HandleSide.Top => new GraphPoint(w / 2f, -1000f),
            HandleSide.Bottom => new GraphPoint(w / 2f, h + 1000f),
            HandleSide.Left => new GraphPoint(-1000f, h / 2f),
            _ => new GraphPoint(w + 1000f, h / 2f),
        };
        var local = ShapeGeometryRegistry.For(node.Shape ?? GraphShape.Rectangle).PerimeterToward(w, h, toward);
        return new GraphPoint(node.X + local.X, node.Y + local.Y);
    }

    private bool IsPerimeterGrip(GraphNode node, GraphHandle handle) =>
        _perimeterGrips.TryGetValue(node.Id, out var grips) && Array.IndexOf(grips, handle) >= 0;

    /// <summary>Whether a graph point is inside a perimeter node's box — the whole node is a drop target.</summary>
    private static bool InsideNode(GraphNode node, GraphPoint p) =>
        p.X >= node.X && p.X <= node.X + node.EffectiveWidth && p.Y >= node.Y && p.Y <= node.Y + node.EffectiveHeight;
```

Also remove the grip cache entry in `OnNodeRemoved` (beside `_builtInLabels.Remove(node.Id);`): `_perimeterGrips.Remove(node.Id);`.

- [ ] **Step 4: Teach position, hit-test, snap and completion about grips**

In `NodeGraph.EdgeRendering.cs`, at the top of `HandlePosition`:

```csharp
        if (IsPerimeterGrip(node, handle) || handle.Id is "perimeter-out" or "perimeter-in")
            return handle.Id is "perimeter-out" or "perimeter-in" ? NodeCentre(node) : GripPosition(node, handle);
```

In `HandleAt`, replace `foreach (var handle in node.Handles)` with a loop over both sets:

```csharp
            foreach (var handle in node.EdgeAttachment == EdgeAttachment.Perimeter ? PerimeterGrips(node) : node.Handles)
```

In `NodeGraph.Connection.cs`, `FindSnapTarget`: inside the node loop, before `foreach (var handle in node.Handles)`, add:

```csharp
            // A perimeter node is a drop target across its whole box: the edge will meet its outline
            // wherever the source lies, so there is no single handle to aim for.
            if (node.EdgeAttachment == EdgeAttachment.Perimeter)
            {
                if (InsideNode(node, p) && !ReferenceEquals(node, _connectionSourceNode) && _connectionSourceHandle?.Kind == HandleKind.Source)
                    return (node, PerimeterGripFor(node, HandleKind.Target));
                continue;
            }
```

In `UpdateConnection`, the pending line's free end snaps to `HandlePosition(snap.Node, snap.Handle)`; for the synthetic target handle that is the node centre, which is what the outline aim wants.

In `CompleteConnection`, after `var connection = Normalise(...)`, null out perimeter handle ids:

```csharp
        if (Nodes[connection.SourceId] is { EdgeAttachment: EdgeAttachment.Perimeter })
            connection = connection with { SourceHandleId = null };
        if (Nodes[connection.TargetId] is { EdgeAttachment: EdgeAttachment.Perimeter })
            connection = connection with { TargetHandleId = null };
```

In `GraphNodeHost.OnPaintForeground`, replace the `if (Node.Connectable) foreach (var handle in Node.Handles)` block's iteration source and gate:

```csharp
        bool showGrips = Node.EdgeAttachment == EdgeAttachment.Perimeter && (Node.Selected || ReferenceEquals(graph.HoveredNode, Node));
        var handles = Node.EdgeAttachment == EdgeAttachment.Perimeter ? (showGrips ? graph.PerimeterGrips(Node) : []) : Node.Handles;
        if (Node.Connectable)
            foreach (var handle in handles)
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraph"`
Expected: all NodeGraph tests pass, including the existing connection and hover suites.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Perimeter.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Connection.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeHost.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs tests/Darkraise.Tests/Win32UI/NodeGraphPerimeterTests.cs
git commit -m "feat(nodegraph): connect from perimeter grips"
```

---

### Task 8: UML structural shapes

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/Shapes/UmlShapes.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/ShapeContent.Uml.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/Shapes/ShapeGeometryRegistry.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphUmlShapeTests.cs`

**Interfaces:**
- Consumes: `PolygonGeometry`, `EllipseGeometry`, `ShapeContent.PaintFamilyDecorations` (partial), `GraphShapeData.Compartments/Stereotype`, `IconPainter.Stroke`.
- Produces: geometries for `UmlClass` (rectangle, compartments painted), `UmlInterface` (rectangle with «interface» stereotype), `UmlPackage` (rectangle with a tab), `UmlComponent` (rectangle with two side tabs), `UmlActor` (stick figure, label below by default), `UmlUseCase` (ellipse), `UmlNote` (folded corner); `ShapeContent.PaintFamilyDecorations` dispatches to `PaintUml(...)`.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphUmlShapeTests
{
    public NodeGraphUmlShapeTests() => ThemeManager.Initialize();

    private static (NodeGraph Graph, GraphNode Node) Node(GraphShape shape)
    {
        var graph = new NodeGraph { Width = 800, Height = 600, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        var node = new GraphNode { Id = "u", Type = "shape", Shape = shape, Label = "Order", X = 50f, Y = 50f, Width = 160f, Height = 120f };
        graph.Nodes.Add(node);
        return (graph, node);
    }

    private static RecordingDrawingContext Paint(NodeGraph graph)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);
        return ctx;
    }

    [Fact]
    public void AClassPaintsItsCompartmentLinesAndText()
    {
        var (graph, node) = Node(GraphShape.UmlClass);
        node.ShapeData = new GraphShapeData
        {
            Compartments = new[] { new[] { "+ id: int", "+ total: decimal" }, new[] { "+ Submit()" } },
        };

        var ctx = Paint(graph);

        Assert.Contains(ctx.Texts, t => t.Text == "+ id: int");
        Assert.Contains(ctx.Texts, t => t.Text == "+ Submit()");
        // Two divider lines: below the name, and between the compartments.
        Assert.True(ctx.Rects.Count(r => r.Op == "DrawLine" && MathF.Abs(r.W - 160f) < 1f) >= 2);
    }

    [Fact]
    public void AnInterfacePaintsItsStereotypeAboveTheName()
    {
        var (graph, _) = Node(GraphShape.UmlInterface);
        var ctx = Paint(graph);

        var stereotype = Assert.Single(ctx.Texts, t => t.Text == "«interface»");
        var name = Assert.Single(ctx.Texts, t => t.Text == "Order");
        Assert.True(stereotype.Y < name.Y);
    }

    [Fact]
    public void AnActorLabelsBelowByDefault()
    {
        var (graph, _) = Node(GraphShape.UmlActor);
        var ctx = Paint(graph);

        var name = Assert.Single(ctx.Texts, t => t.Text == "Order");
        Assert.True(name.Y >= 170f);
    }

    [Theory]
    [InlineData(GraphShape.UmlClass)]
    [InlineData(GraphShape.UmlInterface)]
    [InlineData(GraphShape.UmlPackage)]
    [InlineData(GraphShape.UmlComponent)]
    [InlineData(GraphShape.UmlActor)]
    [InlineData(GraphShape.UmlUseCase)]
    [InlineData(GraphShape.UmlNote)]
    public void EveryUmlShapeHasAPerimeterInsideItsBox(GraphShape shape)
    {
        var g = ShapeGeometryRegistry.For(shape);
        for (int i = 0; i < 8; i++)
        {
            float a = i * MathF.PI / 4f;
            var p = g.PerimeterToward(160f, 120f, new GraphPoint(80f + MathF.Cos(a) * 1000f, 60f + MathF.Sin(a) * 1000f));
            Assert.InRange(p.X, -0.5f, 160.5f);
            Assert.InRange(p.Y, -0.5f, 120.5f);
        }
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphUmlShapeTests"`
Expected: `NotSupportedException` for `UmlClass`.

- [ ] **Step 3: Write the geometries**

`Shapes/UmlShapes.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>A class box: a rectangle whose name sits in a top strip; compartments are painted by <c>ShapeContent</c>.</summary>
internal sealed class UmlClassGeometry : PolygonGeometry
{
    internal static UmlClassGeometry Instance { get; } = new();

    internal const float NameStrip = 26f;

    public override ShapeRect DefaultSize => new(0f, 0f, 160f, 120f);

    internal override GraphPoint[] Vertices(float w, float h) => [new(0f, 0f), new(w, 0f), new(w, h), new(0f, h)];

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? new ShapeRect(ShapeMath.LabelPad, 0f, w - ShapeMath.LabelPad * 2f, NameStrip)
            : ShapeMath.LabelStrip(w, h, placement);
}

/// <summary>An interface: a class box whose name strip also holds the «interface» stereotype.</summary>
internal sealed class UmlInterfaceGeometry : PolygonGeometry
{
    internal static UmlInterfaceGeometry Instance { get; } = new();

    internal const float NameStrip = 40f;

    public override ShapeRect DefaultSize => new(0f, 0f, 160f, 100f);

    internal override GraphPoint[] Vertices(float w, float h) => [new(0f, 0f), new(w, 0f), new(w, h), new(0f, h)];

    /// <summary>The lower half of the strip; the stereotype takes the upper half.</summary>
    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? new ShapeRect(ShapeMath.LabelPad, NameStrip / 2f, w - ShapeMath.LabelPad * 2f, NameStrip / 2f)
            : ShapeMath.LabelStrip(w, h, placement);
}

/// <summary>A package: a body rectangle with a smaller tab on its top-left.</summary>
internal sealed class UmlPackageGeometry : PolygonGeometry
{
    internal static UmlPackageGeometry Instance { get; } = new();

    internal const float TabHeight = 16f;

    public override ShapeRect DefaultSize => new(0f, 0f, 160f, 110f);

    internal override GraphPoint[] Vertices(float w, float h)
    {
        float tabW = MathF.Min(w * 0.4f, 70f);
        return [new(0f, 0f), new(tabW, 0f), new(tabW, TabHeight), new(w, TabHeight), new(w, h), new(0f, h)];
    }

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? new ShapeRect(ShapeMath.LabelPad, TabHeight, w - ShapeMath.LabelPad * 2f, h - TabHeight)
            : ShapeMath.LabelStrip(w, h, placement);
}

/// <summary>A component: a rectangle; the two small side tabs are decoration and do not move the perimeter.</summary>
internal sealed class UmlComponentGeometry : PolygonGeometry
{
    internal static UmlComponentGeometry Instance { get; } = new();

    internal const float TabWidth = 18f;

    internal const float TabHeight = 10f;

    public override ShapeRect DefaultSize => new(0f, 0f, 160f, 90f);

    internal override GraphPoint[] Vertices(float w, float h) => [new(0f, 0f), new(w, 0f), new(w, h), new(0f, h)];

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? ShapeMath.LabelInset(w, h, TabWidth, ShapeMath.LabelPad)
            : ShapeMath.LabelStrip(w, h, placement);
}

/// <summary>
/// An actor: a stick figure. The perimeter is its bounding box so edges attach around the figure;
/// the label defaults below because there is no room inside a figure for text.
/// </summary>
internal sealed class UmlActorGeometry : PolygonGeometry
{
    internal static UmlActorGeometry Instance { get; } = new();

    public override ShapeRect DefaultSize => new(0f, 0f, 40f, 70f);

    internal override GraphPoint[] Vertices(float w, float h) => [new(0f, 0f), new(w, 0f), new(w, h), new(0f, h)];

    /// <summary>The figure is stroked, not filled; the outline path is the figure itself.</summary>
    public override void Outline(IPathBuilder path, float w, float h, float cornerRadius)
    {
        float headR = MathF.Min(w, h) * 0.18f;
        float cx = w / 2f;
        path.AddEllipse(cx - headR, 0f, headR * 2f, headR * 2f);
        path.StartFigure();
        path.MoveTo(cx, headR * 2f);
        path.LineTo(cx, h * 0.62f);          // spine
        path.StartFigure();
        path.MoveTo(0f, h * 0.35f);
        path.LineTo(w, h * 0.35f);           // arms
        path.StartFigure();
        path.MoveTo(cx, h * 0.62f);
        path.LineTo(0f, h);                  // left leg
        path.StartFigure();
        path.MoveTo(cx, h * 0.62f);
        path.LineTo(w, h);                   // right leg
    }

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Above ? ShapeMath.LabelStrip(w, h, placement) : ShapeMath.LabelStrip(w, h, LabelPlacement.Below);
}

/// <summary>A use case is an ellipse with the ellipse's own attachment.</summary>
internal sealed class UmlUseCaseGeometry : IShapeGeometry
{
    internal static UmlUseCaseGeometry Instance { get; } = new();

    public ShapeRect DefaultSize => new(0f, 0f, 150f, 70f);

    public void Outline(IPathBuilder path, float w, float h, float cornerRadius) => EllipseGeometry.Instance.Outline(path, w, h, cornerRadius);

    public GraphPoint PerimeterToward(float w, float h, GraphPoint target) => EllipseGeometry.Instance.PerimeterToward(w, h, target);

    public ShapeRect LabelRect(float w, float h, LabelPlacement placement) => EllipseGeometry.Instance.LabelRect(w, h, placement);
}

/// <summary>A note: a rectangle with the top-right corner folded.</summary>
internal sealed class UmlNoteGeometry : PolygonGeometry
{
    internal static UmlNoteGeometry Instance { get; } = new();

    internal const float Fold = 14f;

    public override ShapeRect DefaultSize => new(0f, 0f, 150f, 80f);

    internal override GraphPoint[] Vertices(float w, float h) =>
        [new(0f, 0f), new(w - Fold, 0f), new(w, Fold), new(w, h), new(0f, h)];
}
```

Register in `ShapeGeometryRegistry.For`:

```csharp
            GraphShape.UmlClass => UmlClassGeometry.Instance,
            GraphShape.UmlInterface => UmlInterfaceGeometry.Instance,
            GraphShape.UmlPackage => UmlPackageGeometry.Instance,
            GraphShape.UmlComponent => UmlComponentGeometry.Instance,
            GraphShape.UmlActor => UmlActorGeometry.Instance,
            GraphShape.UmlUseCase => UmlUseCaseGeometry.Instance,
            GraphShape.UmlNote => UmlNoteGeometry.Instance,
```

- [ ] **Step 4: Write the decorations**

`ShapeContent.Uml.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

internal sealed partial class ShapeContent
{
    [ThemeExempt("compartment text metrics in graph units, not themed chrome")]
    private const float CompartmentLineHeight = 16f;

    partial void PaintFamilyDecorations(IDrawingContext ctx, IShapeGeometry geometry, float w, float h, ResolvedStyle style)
    {
        switch (_node.Shape)
        {
            case GraphShape.UmlClass:
                PaintCompartments(ctx, w, h, UmlClassGeometry.NameStrip, style);
                break;
            case GraphShape.UmlInterface:
                PaintStereotype(ctx, w, "«interface»", style);
                PaintCompartments(ctx, w, h, UmlInterfaceGeometry.NameStrip, style);
                break;
            case GraphShape.UmlComponent:
                PaintComponentTabs(ctx, h, style);
                break;
            case GraphShape.UmlNote:
                PaintNoteFold(ctx, w, style);
                break;
        }

        PaintBpmnDecorations(ctx, geometry, w, h, style);
    }

    /// <summary>Implemented by the BPMN partial; empty until it exists.</summary>
    partial void PaintBpmnDecorations(IDrawingContext ctx, IShapeGeometry geometry, float w, float h, ResolvedStyle style);

    private void PaintStereotype(IDrawingContext ctx, float w, string text, ResolvedStyle style)
    {
        string shown = _node.ShapeData?.Stereotype is { Length: > 0 } custom ? $"«{custom}»" : text;
        float size = Tokens.FontSizeCaption;
        var (tw, th) = ctx.MeasureText(shown, Tokens.FontFamily, size, 0);
        ctx.DrawText(shown, Tokens.FontFamily, size, 0, style.TextColor, (w - tw) / 2f, ShapeMath.LabelPad / 2f, tw + 1f, th + 1f);
    }

    /// <summary>Divider under the name, then each compartment's lines with a divider between compartments.</summary>
    private void PaintCompartments(IDrawingContext ctx, float w, float h, float nameStrip, ResolvedStyle style)
    {
        ctx.DrawLine(0f, nameStrip, w, nameStrip, style.Stroke, style.StrokeWidth);
        var compartments = _node.ShapeData?.Compartments ?? [];
        float y = nameStrip + ShapeMath.LabelPad / 2f;
        float size = Tokens.FontSizeCaption;

        for (int c = 0; c < compartments.Count; c++)
        {
            if (c > 0)
            {
                ctx.DrawLine(0f, y - ShapeMath.LabelPad / 2f, w, y - ShapeMath.LabelPad / 2f, style.Stroke, style.StrokeWidth);
            }

            foreach (string line in compartments[c])
            {
                if (y + CompartmentLineHeight > h)
                    return;
                var (tw, th) = ctx.MeasureText(line, Tokens.FontFamily, size, 0);
                ctx.DrawText(line, Tokens.FontFamily, size, 0, style.TextColor, ShapeMath.LabelPad, y, tw + 1f, th + 1f);
                y += CompartmentLineHeight;
            }

            y += ShapeMath.LabelPad;
        }
    }

    private void PaintComponentTabs(IDrawingContext ctx, float h, ResolvedStyle style)
    {
        float tw = UmlComponentGeometry.TabWidth;
        float th = UmlComponentGeometry.TabHeight;
        foreach (float y in new[] { h * 0.3f, h * 0.55f })
        {
            ctx.FillRectangle(-tw / 2f, y, tw, th, style.Fill);
            ctx.DrawRectangle(-tw / 2f, y, tw, th, style.Stroke, style.StrokeWidth);
        }
    }

    private void PaintNoteFold(IDrawingContext ctx, float w, ResolvedStyle style)
    {
        float f = UmlNoteGeometry.Fold;
        using var fold = ctx.CreatePath();
        fold.MoveTo(w - f, 0f);
        fold.LineTo(w - f, f);
        fold.LineTo(w, f);
        ctx.StrokePath(fold, style.Stroke, style.StrokeWidth);
    }
}
```

The actor's `Outline` is a set of open figures, so the `ShapeContent.OnPaintContent` fill would paint nothing useful and the stroke draws the figure — no special case is needed. `UmlActorGeometry.LabelRect` ignores `Inside`, which is what "labels below by default" means.

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphUmlShapeTests|FullyQualifiedName~NodeGraphShapeContentTests"`
Expected: all pass. If `DrawLine` is recorded under a different `Op` name in `RecordingDrawingContext` (line 267), match that name in the compartment test.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/Shapes/UmlShapes.cs src/Darkraise.Win32UI/Controls/NodeGraph/ShapeContent.Uml.cs src/Darkraise.Win32UI/Controls/NodeGraph/Shapes/ShapeGeometryRegistry.cs tests/Darkraise.Tests/Win32UI/NodeGraphUmlShapeTests.cs
git commit -m "feat(nodegraph): add UML structural shapes"
```

---

### Task 9: BPMN events, gateways and data shapes

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/Shapes/BpmnShapes.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/ShapeContent.Bpmn.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/Shapes/ShapeGeometryRegistry.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphBpmnShapeTests.cs`

**Interfaces:**
- Consumes: `EllipseGeometry`, `DiamondGeometry`, `PolygonGeometry`, `CylinderGeometry`, `IconPainter.Stroke`, `GraphShapeData.EventIcon`.
- Produces: geometries for `BpmnStartEvent` (thin circle), `BpmnIntermediateEvent` (double circle), `BpmnEndEvent` (thick circle), the four gateways (diamond + glyph), `BpmnDataObject` (page with folded corner), `BpmnDataStore` (cylinder); `ShapeContent.PaintBpmnDecorations` painting the event rings, event icons and gateway glyphs. Task 10 adds tasks, sub-processes, pools and lanes to the same files.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphBpmnShapeTests
{
    public NodeGraphBpmnShapeTests() => ThemeManager.Initialize();

    private static (NodeGraph Graph, GraphNode Node) Node(GraphShape shape, float w = 40f, float h = 40f)
    {
        var graph = new NodeGraph { Width = 800, Height = 600, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        var node = new GraphNode { Id = "b", Type = "shape", Shape = shape, X = 50f, Y = 50f, Width = w, Height = h };
        graph.Nodes.Add(node);
        return (graph, node);
    }

    private static RecordingDrawingContext Paint(NodeGraph graph)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);
        return ctx;
    }

    [Fact]
    public void AnIntermediateEventPaintsTwoRings()
    {
        var (graph, _) = Node(GraphShape.BpmnIntermediateEvent);
        var ctx = Paint(graph);
        Assert.True(ctx.Rects.Count(r => r.Op == "StrokePath") + ctx.Rects.Count(r => r.Op == "DrawEllipse") >= 2);
    }

    [Fact]
    public void AnEndEventStrokesThickerThanAStartEvent()
    {
        var (startGraph, _) = Node(GraphShape.BpmnStartEvent);
        var (endGraph, _) = Node(GraphShape.BpmnEndEvent);
        float start = Paint(startGraph).Rects.Where(r => r.Op == "StrokePath").Max(r => r.Thickness);
        float end = Paint(endGraph).Rects.Where(r => r.Op == "StrokePath").Max(r => r.Thickness);
        Assert.True(end > start);
    }

    [Fact]
    public void ATimerEventPaintsItsIcon()
    {
        var (graph, node) = Node(GraphShape.BpmnStartEvent);
        node.ShapeData = new GraphShapeData { EventIcon = BpmnEventIcon.Timer };
        int without = Paint(graph).Rects.Count;
        node.ShapeData.EventIcon = BpmnEventIcon.None;
        int none = Paint(graph).Rects.Count;
        Assert.True(without > none, "the timer glyph should add paint operations");
    }

    [Fact]
    public void AParallelGatewayPaintsAPlus()
    {
        var (graph, _) = Node(GraphShape.BpmnParallelGateway, 50f, 50f);
        var ctx = Paint(graph);
        // Two lines crossing at the centre of the 50x50 box at (75,75): one horizontal, one vertical.
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.H < 1f && r.W > 10f);
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.W < 1f && r.H > 10f);
    }

    [Theory]
    [InlineData(GraphShape.BpmnStartEvent)]
    [InlineData(GraphShape.BpmnExclusiveGateway)]
    [InlineData(GraphShape.BpmnDataObject)]
    [InlineData(GraphShape.BpmnDataStore)]
    public void EventsGatewaysAndDataHavePerimetersInsideTheirBox(GraphShape shape)
    {
        var g = ShapeGeometryRegistry.For(shape);
        for (int i = 0; i < 8; i++)
        {
            float a = i * MathF.PI / 4f;
            var p = g.PerimeterToward(60f, 60f, new GraphPoint(30f + MathF.Cos(a) * 1000f, 30f + MathF.Sin(a) * 1000f));
            Assert.InRange(p.X, -0.5f, 60.5f);
            Assert.InRange(p.Y, -0.5f, 60.5f);
        }
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphBpmnShapeTests"`
Expected: `NotSupportedException` for the BPMN members.

- [ ] **Step 3: Write the geometries**

`Shapes/BpmnShapes.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>A BPMN event: a circle. Which ring style it paints is <c>ShapeContent</c>'s decision, from the shape kind.</summary>
internal sealed class BpmnEventGeometry : IShapeGeometry
{
    internal static BpmnEventGeometry Instance { get; } = new();

    public ShapeRect DefaultSize => new(0f, 0f, 40f, 40f);

    public void Outline(IPathBuilder path, float w, float h, float cornerRadius) => path.AddEllipse(0f, 0f, w, h);

    public GraphPoint PerimeterToward(float w, float h, GraphPoint target) => EllipseGeometry.Instance.PerimeterToward(w, h, target);

    /// <summary>Events are labelled below: the circle holds an icon, not text.</summary>
    public ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        ShapeMath.LabelStrip(w, h, placement == LabelPlacement.Above ? LabelPlacement.Above : LabelPlacement.Below);
}

/// <summary>A gateway: a diamond labelled below, with a kind glyph inside.</summary>
internal sealed class BpmnGatewayGeometry : PolygonGeometry
{
    internal static BpmnGatewayGeometry Instance { get; } = new();

    public override ShapeRect DefaultSize => new(0f, 0f, 50f, 50f);

    internal override GraphPoint[] Vertices(float w, float h) => DiamondGeometry.Instance.Vertices(w, h);

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        ShapeMath.LabelStrip(w, h, placement == LabelPlacement.Above ? LabelPlacement.Above : LabelPlacement.Below);
}

/// <summary>A data object: a page with the top-right corner folded, labelled below.</summary>
internal sealed class BpmnDataObjectGeometry : PolygonGeometry
{
    internal static BpmnDataObjectGeometry Instance { get; } = new();

    internal const float Fold = 10f;

    public override ShapeRect DefaultSize => new(0f, 0f, 36f, 48f);

    internal override GraphPoint[] Vertices(float w, float h) =>
        [new(0f, 0f), new(w - Fold, 0f), new(w, Fold), new(w, h), new(0f, h)];

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        ShapeMath.LabelStrip(w, h, placement == LabelPlacement.Above ? LabelPlacement.Above : LabelPlacement.Below);
}

/// <summary>A data store is the cylinder, labelled below.</summary>
internal sealed class BpmnDataStoreGeometry : IShapeGeometry
{
    internal static BpmnDataStoreGeometry Instance { get; } = new();

    public ShapeRect DefaultSize => new(0f, 0f, 50f, 50f);

    public void Outline(IPathBuilder path, float w, float h, float cornerRadius) => CylinderGeometry.Instance.Outline(path, w, h, cornerRadius);

    public GraphPoint PerimeterToward(float w, float h, GraphPoint target) => CylinderGeometry.Instance.PerimeterToward(w, h, target);

    public ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        ShapeMath.LabelStrip(w, h, placement == LabelPlacement.Above ? LabelPlacement.Above : LabelPlacement.Below);
}
```

Register:

```csharp
            GraphShape.BpmnStartEvent or GraphShape.BpmnIntermediateEvent or GraphShape.BpmnEndEvent => BpmnEventGeometry.Instance,
            GraphShape.BpmnExclusiveGateway or GraphShape.BpmnParallelGateway or GraphShape.BpmnInclusiveGateway or GraphShape.BpmnEventGateway => BpmnGatewayGeometry.Instance,
            GraphShape.BpmnDataObject => BpmnDataObjectGeometry.Instance,
            GraphShape.BpmnDataStore => BpmnDataStoreGeometry.Instance,
```

- [ ] **Step 4: Write the decorations**

`ShapeContent.Bpmn.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

internal sealed partial class ShapeContent
{
    [ThemeExempt("BPMN ring geometry in graph units, not themed chrome")]
    private const float EndEventStrokeMultiplier = 3f;

    [ThemeExempt("BPMN ring geometry in graph units, not themed chrome")]
    private const float InnerRingInset = 4f;

    partial void PaintBpmnDecorations(IDrawingContext ctx, IShapeGeometry geometry, float w, float h, ResolvedStyle style)
    {
        switch (_node.Shape)
        {
            case GraphShape.BpmnStartEvent:
                PaintEventIcon(ctx, w, h, style);
                break;
            case GraphShape.BpmnIntermediateEvent:
                ctx.DrawEllipse(InnerRingInset, InnerRingInset, w - InnerRingInset * 2f, h - InnerRingInset * 2f, style.Stroke, style.StrokeWidth);
                PaintEventIcon(ctx, w, h, style);
                break;
            case GraphShape.BpmnEndEvent:
                // The outline was stroked at the style width; the end event's thick ring goes over it.
                ctx.DrawEllipse(0f, 0f, w, h, style.Stroke, style.StrokeWidth * EndEventStrokeMultiplier);
                PaintEventIcon(ctx, w, h, style);
                break;
            case GraphShape.BpmnExclusiveGateway:
                PaintGatewayCross(ctx, w, h, style, rotated: true);
                break;
            case GraphShape.BpmnParallelGateway:
                PaintGatewayCross(ctx, w, h, style, rotated: false);
                break;
            case GraphShape.BpmnInclusiveGateway:
                ctx.DrawEllipse(w * 0.28f, h * 0.28f, w * 0.44f, h * 0.44f, style.Stroke, style.StrokeWidth * 1.5f);
                break;
            case GraphShape.BpmnEventGateway:
                ctx.DrawEllipse(w * 0.22f, h * 0.22f, w * 0.56f, h * 0.56f, style.Stroke, style.StrokeWidth);
                ctx.DrawEllipse(w * 0.3f, h * 0.3f, w * 0.4f, h * 0.4f, style.Stroke, style.StrokeWidth);
                break;
            case GraphShape.BpmnDataObject:
                {
                    float f = BpmnDataObjectGeometry.Fold;
                    using var fold = ctx.CreatePath();
                    fold.MoveTo(w - f, 0f);
                    fold.LineTo(w - f, f);
                    fold.LineTo(w, f);
                    ctx.StrokePath(fold, style.Stroke, style.StrokeWidth);
                    break;
                }
        }

        PaintBpmnActivityDecorations(ctx, w, h, style);
    }

    /// <summary>Tasks, sub-processes, pools and lanes — the next task's partial; empty until then.</summary>
    partial void PaintBpmnActivityDecorations(IDrawingContext ctx, float w, float h, ResolvedStyle style);

    private void PaintEventIcon(IDrawingContext ctx, float w, float h, ResolvedStyle style)
    {
        var kind = _node.ShapeData?.EventIcon ?? BpmnEventIcon.None;
        if (kind == BpmnEventIcon.None)
            return;

        var icon = kind switch
        {
            BpmnEventIcon.Message => IconKind.Mail,
            BpmnEventIcon.Timer => IconKind.Clock,
            _ => IconKind.AlertTriangle,
        };
        float size = MathF.Min(w, h) * 0.5f;
        IconPainter.Stroke(ctx, icon, (w - size) / 2f, (h - size) / 2f, size, style.Stroke, 1.6f);
    }

    /// <summary>An X (exclusive) or a + (parallel) filling the middle 40% of the diamond.</summary>
    private static void PaintGatewayCross(IDrawingContext ctx, float w, float h, ResolvedStyle style, bool rotated)
    {
        float cx = w / 2f, cy = h / 2f;
        float r = MathF.Min(w, h) * 0.2f;
        float width = style.StrokeWidth * 1.5f;
        if (rotated)
        {
            ctx.DrawLine(cx - r, cy - r, cx + r, cy + r, style.Stroke, width);
            ctx.DrawLine(cx - r, cy + r, cx + r, cy - r, style.Stroke, width);
        }
        else
        {
            ctx.DrawLine(cx - r, cy, cx + r, cy, style.Stroke, width);
            ctx.DrawLine(cx, cy - r, cx, cy + r, style.Stroke, width);
        }
    }
}
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphBpmnShapeTests|FullyQualifiedName~NodeGraphUmlShapeTests"`
Expected: all pass. `AnEndEventStrokesThickerThanAStartEvent` reads `Thickness` from `StrokePath` records only; if `DrawEllipse` is what carries the thick ring, widen the query to `r.Op is "StrokePath" or "DrawEllipse"`.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/Shapes/BpmnShapes.cs src/Darkraise.Win32UI/Controls/NodeGraph/ShapeContent.Bpmn.cs src/Darkraise.Win32UI/Controls/NodeGraph/Shapes/ShapeGeometryRegistry.cs tests/Darkraise.Tests/Win32UI/NodeGraphBpmnShapeTests.cs
git commit -m "feat(nodegraph): add BPMN event, gateway and data shapes"
```

---

### Task 10: BPMN tasks, sub-processes, pools and lanes

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/Shapes/BpmnShapes.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/ShapeContent.BpmnActivity.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/Shapes/ShapeGeometryRegistry.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphBpmnShapeTests.cs`

**Interfaces:**
- Consumes: `RoundedRectangleGeometry`, `RectangleGeometry`, `ShapeContent.PaintBpmnActivityDecorations` (partial), `GraphShapeData.TaskMarker`, `GraphShapeData.Compartments` (pool/lane title), `IconPainter.Stroke`.
- Produces: `BpmnTaskGeometry` (rounded rectangle), `BpmnSubProcessGeometry` (rounded rectangle with a boxed plus at the bottom), `BpmnPoolGeometry` and `BpmnLaneGeometry` (rectangles with a title band on the left; label rect excludes the band); decorations for the task marker (top-left icon), the sub-process marker, and the pool/lane title text drawn in the band.

**Implementer:** dcc-superpower-companions:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Add the failing tests**

```csharp
    [Fact]
    public void AUserTaskPaintsItsMarkerTopLeft()
    {
        var (graph, node) = Node(GraphShape.BpmnTask, 120f, 70f);
        node.ShapeData = new GraphShapeData { TaskMarker = BpmnTaskMarker.User };
        int withMarker = Paint(graph).Rects.Count;
        node.ShapeData.TaskMarker = BpmnTaskMarker.None;
        int without = Paint(graph).Rects.Count;
        Assert.True(withMarker > without);
    }

    [Fact]
    public void ASubProcessPaintsABoxedPlusAtTheBottomCentre()
    {
        var (graph, _) = Node(GraphShape.BpmnSubProcess, 120f, 70f);
        var ctx = Paint(graph);
        // The marker box is a DrawRectangle roughly 12x12 near the bottom centre (node at 50,50; centre x = 110).
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRectangle" && r.W < 16f && r.H < 16f && MathF.Abs(r.X + r.W / 2f - 110f) < 2f && r.Y > 100f);
    }

    [Fact]
    public void APoolDrawsItsTitleInTheSideBand()
    {
        var (graph, node) = Node(GraphShape.BpmnPool, 400f, 200f);
        node.ShapeData = new GraphShapeData { Compartments = new[] { new[] { "Customer" } } };
        var ctx = Paint(graph);

        var title = Assert.Single(ctx.Texts, t => t.Text == "Customer");
        Assert.True(title.X < 50f + BpmnPoolGeometry.BandWidth + 1f);
        // The band divider runs the full height at x = 50 + BandWidth.
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.W < 1f && MathF.Abs(r.H - 200f) < 1f);
    }

    [Fact]
    public void ALaneAttachedToAPoolMovesWithIt()
    {
        var graph = new NodeGraph { Width = 800, Height = 600, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        var pool = new GraphNode { Id = "pool", Type = "shape", Shape = GraphShape.BpmnPool, X = 0f, Y = 0f, Width = 400f, Height = 200f };
        var lane = new GraphNode { Id = "lane", Type = "shape", Shape = GraphShape.BpmnLane, X = 30f, Y = 0f, Width = 370f, Height = 100f };
        graph.Nodes.Add(pool);
        graph.Nodes.Add(lane);
        lane.ParentId = "pool";

        pool.SetPosition(50f, 20f);

        Assert.Equal(80f, lane.X);
        Assert.Equal(20f, lane.Y);
    }
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphBpmnShapeTests"`
Expected: `NotSupportedException` for `BpmnTask`.

- [ ] **Step 3: Add the geometries** to `Shapes/BpmnShapes.cs`

```csharp
/// <summary>A task: a rounded rectangle. The marker in its corner is decoration.</summary>
internal sealed class BpmnTaskGeometry : IShapeGeometry
{
    internal static BpmnTaskGeometry Instance { get; } = new();

    public ShapeRect DefaultSize => new(0f, 0f, 120f, 70f);

    public void Outline(IPathBuilder path, float w, float h, float cornerRadius) => RoundedRectangleGeometry.Instance.Outline(path, w, h, cornerRadius);

    public GraphPoint PerimeterToward(float w, float h, GraphPoint target) => RoundedRectangleGeometry.Instance.PerimeterToward(w, h, target);

    public ShapeRect LabelRect(float w, float h, LabelPlacement placement) => RoundedRectangleGeometry.Instance.LabelRect(w, h, placement);
}

/// <summary>A collapsed sub-process: a task whose label sits above the bottom marker.</summary>
internal sealed class BpmnSubProcessGeometry : IShapeGeometry
{
    internal static BpmnSubProcessGeometry Instance { get; } = new();

    internal const float MarkerSize = 12f;

    public ShapeRect DefaultSize => new(0f, 0f, 120f, 70f);

    public void Outline(IPathBuilder path, float w, float h, float cornerRadius) => RoundedRectangleGeometry.Instance.Outline(path, w, h, cornerRadius);

    public GraphPoint PerimeterToward(float w, float h, GraphPoint target) => RoundedRectangleGeometry.Instance.PerimeterToward(w, h, target);

    public ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? ShapeMath.LabelInset(w, h - MarkerSize - ShapeMath.LabelPad, ShapeMath.LabelPad, ShapeMath.LabelPad)
            : ShapeMath.LabelStrip(w, h, placement);
}

/// <summary>A pool: a rectangle with a rotated-title band down its left side. The label rect is
/// the body to the right of the band; the title comes from ShapeData and is painted in the band.</summary>
internal sealed class BpmnPoolGeometry : PolygonGeometry
{
    internal static BpmnPoolGeometry Instance { get; } = new();

    internal const float BandWidth = 28f;

    public override ShapeRect DefaultSize => new(0f, 0f, 480f, 220f);

    internal override GraphPoint[] Vertices(float w, float h) => [new(0f, 0f), new(w, 0f), new(w, h), new(0f, h)];

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? new ShapeRect(BandWidth + ShapeMath.LabelPad, ShapeMath.LabelPad, w - BandWidth - ShapeMath.LabelPad * 2f, ShapeMath.LabelStripHeight)
            : ShapeMath.LabelStrip(w, h, placement);
}

/// <summary>A lane: a pool band without the outer weight; same layout, narrower band.</summary>
internal sealed class BpmnLaneGeometry : PolygonGeometry
{
    internal static BpmnLaneGeometry Instance { get; } = new();

    internal const float BandWidth = 22f;

    public override ShapeRect DefaultSize => new(0f, 0f, 450f, 100f);

    internal override GraphPoint[] Vertices(float w, float h) => [new(0f, 0f), new(w, 0f), new(w, h), new(0f, h)];

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? new ShapeRect(BandWidth + ShapeMath.LabelPad, ShapeMath.LabelPad, w - BandWidth - ShapeMath.LabelPad * 2f, ShapeMath.LabelStripHeight)
            : ShapeMath.LabelStrip(w, h, placement);
}
```

Register:

```csharp
            GraphShape.BpmnTask => BpmnTaskGeometry.Instance,
            GraphShape.BpmnSubProcess => BpmnSubProcessGeometry.Instance,
            GraphShape.BpmnPool => BpmnPoolGeometry.Instance,
            GraphShape.BpmnLane => BpmnLaneGeometry.Instance,
```

With every member mapped, replace the registry's default arm `_ => throw ...` with `_ => RectangleGeometry.Instance` — the exhaustive switch no longer needs a throw, and a future enum member should paint a rectangle rather than crash a canvas.

- [ ] **Step 4: Write the decorations**

`ShapeContent.BpmnActivity.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

internal sealed partial class ShapeContent
{
    [ThemeExempt("task marker geometry in graph units, not themed chrome")]
    private const float TaskMarkerSize = 14f;

    partial void PaintBpmnActivityDecorations(IDrawingContext ctx, float w, float h, ResolvedStyle style)
    {
        switch (_node.Shape)
        {
            case GraphShape.BpmnTask:
                PaintTaskMarker(ctx, style);
                break;
            case GraphShape.BpmnSubProcess:
                PaintTaskMarker(ctx, style);
                PaintBoxedPlus(ctx, (w - BpmnSubProcessGeometry.MarkerSize) / 2f, h - BpmnSubProcessGeometry.MarkerSize - ShapeMath.LabelPad / 2f, BpmnSubProcessGeometry.MarkerSize, style);
                break;
            case GraphShape.BpmnPool:
                PaintBand(ctx, h, BpmnPoolGeometry.BandWidth, style);
                break;
            case GraphShape.BpmnLane:
                PaintBand(ctx, h, BpmnLaneGeometry.BandWidth, style);
                break;
        }
    }

    private void PaintTaskMarker(IDrawingContext ctx, ResolvedStyle style)
    {
        var marker = _node.ShapeData?.TaskMarker ?? BpmnTaskMarker.None;
        if (marker == BpmnTaskMarker.None)
            return;

        if (marker == BpmnTaskMarker.SubProcess)
        {
            PaintBoxedPlus(ctx, ShapeMath.LabelPad, ShapeMath.LabelPad, TaskMarkerSize - 2f, style);
            return;
        }

        var icon = marker switch
        {
            BpmnTaskMarker.User => IconKind.User,
            BpmnTaskMarker.Service => IconKind.Settings,
            _ => IconKind.FileCode,
        };
        IconPainter.Stroke(ctx, icon, ShapeMath.LabelPad, ShapeMath.LabelPad, TaskMarkerSize, style.Stroke, 1.5f);
    }

    private static void PaintBoxedPlus(IDrawingContext ctx, float x, float y, float size, ResolvedStyle style)
    {
        ctx.DrawRectangle(x, y, size, size, style.Stroke, style.StrokeWidth);
        ctx.DrawLine(x + size * 0.25f, y + size / 2f, x + size * 0.75f, y + size / 2f, style.Stroke, style.StrokeWidth);
        ctx.DrawLine(x + size / 2f, y + size * 0.25f, x + size / 2f, y + size * 0.75f, style.Stroke, style.StrokeWidth);
    }

    /// <summary>The title band: a divider the full height, and the first compartment line drawn
    /// rotated a quarter turn so it reads bottom-to-top like every BPMN tool.</summary>
    private void PaintBand(IDrawingContext ctx, float h, float bandWidth, ResolvedStyle style)
    {
        ctx.DrawLine(bandWidth, 0f, bandWidth, h, style.Stroke, style.StrokeWidth);

        string title = _node.ShapeData?.Compartments is { Count: > 0 } c && c[0].Count > 0 ? c[0][0] : "";
        if (title.Length == 0)
            return;

        float size = Tokens.FontSizeCaption;
        var (tw, th) = ctx.MeasureText(title, Tokens.FontFamily, size, 0);
        uint state = ctx.SaveState();
        ctx.Translate(bandWidth / 2f, h / 2f);
        ctx.Rotate(-90f);
        ctx.DrawText(title, Tokens.FontFamily, size, 0, style.TextColor, -tw / 2f, -th / 2f, tw + 1f, th + 1f);
        ctx.RestoreState(state);
    }
}
```

`IDrawingContext.Rotate(float angle)` takes degrees in this framework (`RecordingDrawingContext.Rotate` at line 180 converts with `MathF.PI / 180f`); verify that line when implementing and adjust the argument if it takes radians.

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphBpmnShapeTests"`
Expected: 9 passed. `APoolDrawsItsTitleInTheSideBand` records the text under the rotated transform; `RecordedText.X` is the transformed origin, which stays inside the band.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/Shapes/BpmnShapes.cs src/Darkraise.Win32UI/Controls/NodeGraph/ShapeContent.BpmnActivity.cs src/Darkraise.Win32UI/Controls/NodeGraph/Shapes/ShapeGeometryRegistry.cs tests/Darkraise.Tests/Win32UI/NodeGraphBpmnShapeTests.cs
git commit -m "feat(nodegraph): add BPMN activities, pools and lanes"
```

---
### Task 11: Edge dash and corner radius

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdge.cs` (after `StrokeWidth`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs` (`PathFor`, `PaintEdge`)
- Modify: `tests/Darkraise.Tests/Win32UI/RecordingDrawingContext.cs` (record the dashed `StrokePath` overload)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphEdgeStyleTests.cs`

**Interfaces:**
- Consumes: `GraphDash`, `GraphDashStyles.Resolve`, `DashStyle`.
- Produces: `GraphEdge.Dash : GraphDash` (restyle), `GraphEdge.CustomDash : DashStyle?` (restyle), `GraphEdge.CornerRadius : float` (default 5, reroute); `PathFor` passes `BorderRadius: edge.CornerRadius`; `PaintEdge` strokes with the dashed overload when the dash is not solid; `RecordingDrawingContext.Dashes : List<DashStyle>` parallel to dashed stroke records.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphEdgeStyleTests
{
    public NodeGraphEdgeStyleTests() => ThemeManager.Initialize();

    internal static NodeGraph TwoNodes(GraphEdgeRouting routing = GraphEdgeRouting.Straight)
    {
        var graph = new NodeGraph { Width = 800, Height = 600, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Nodes.Add(new GraphNode { Id = "a", X = 0f, Y = 0f, Width = 100f, Height = 50f });
        graph.Nodes.Add(new GraphNode { Id = "b", X = 300f, Y = 200f, Width = 100f, Height = 50f });
        graph.Edges.Add(new GraphEdge { Id = "e", SourceId = "a", TargetId = "b", Routing = routing });
        return graph;
    }

    [Fact]
    public void ADashedEdgeStrokesWithADashStyle()
    {
        var graph = TwoNodes();
        graph.Edges["e"]!.Dash = GraphDash.Dashed;
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Contains(ctx.Dashes, d => !d.Equals(DashStyle.Solid));
    }

    [Fact]
    public void ASolidEdgeRecordsNoDash()
    {
        var graph = TwoNodes();
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Empty(ctx.Dashes);
    }

    [Fact]
    public void DashIsARestyleNotAReroute()
    {
        var graph = TwoNodes();
        var edge = graph.Edges["e"]!;
        _ = graph.PathFor(edge);
        int rebuilds = graph.EdgeGeometryRebuildCountForTests;
        int restyles = graph.RestyleCountForTests;

        edge.Dash = GraphDash.Dotted;
        _ = graph.PathFor(edge);

        Assert.Equal(rebuilds, graph.EdgeGeometryRebuildCountForTests);
        Assert.Equal(restyles + 1, graph.RestyleCountForTests);
    }

    [Fact]
    public void CornerRadiusReachesTheSmoothStepRouter()
    {
        var graph = TwoNodes(GraphEdgeRouting.SmoothStep);
        var edge = graph.Edges["e"]!;
        var before = graph.PathFor(edge)!;
        edge.CornerRadius = 0f;
        var after = graph.PathFor(edge)!;

        Assert.Contains(before.Segments, s => s.Kind == EdgeSegmentKind.ArcTo);
        Assert.DoesNotContain(after.Segments, s => s.Kind == EdgeSegmentKind.ArcTo);
    }

    [Fact]
    public void CornerRadiusRejectsNegative()
    {
        var edge = new GraphEdge { SourceId = "a", TargetId = "b" };
        Assert.Throws<ArgumentOutOfRangeException>(() => edge.CornerRadius = -1f);
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphEdgeStyleTests"`
Expected: build errors on `Dash`, `CornerRadius`, `ctx.Dashes`.

- [ ] **Step 3: Add the properties** to `GraphEdge`, after `StrokeWidth`:

```csharp
    private GraphDash _dash;

    /// <summary>Dash pattern for the stroke. Paint-only, like <see cref="Stroke"/>.</summary>
    public GraphDash Dash
    {
        get => _dash;
        set
        {
            if (_dash == value)
                return;
            _dash = value;
            Owner?.OnEdgeRestyled();
        }
    }

    private DashStyle? _customDash;

    /// <summary>Read only when <see cref="Dash"/> is <see cref="GraphDash.Custom"/>.</summary>
    public DashStyle? CustomDash
    {
        get => _customDash;
        set
        {
            if (Nullable.Equals(_customDash, value))
                return;
            _customDash = value;
            Owner?.OnEdgeRestyled();
        }
    }

    private float _cornerRadius = 5f;

    /// <summary>
    /// Fillet radius for <see cref="GraphEdgeRouting.SmoothStep"/> and its waypoint bends, in graph
    /// units; 0 gives square corners. Moves points of the route, so it reroutes rather than restyles.
    /// </summary>
    public float CornerRadius
    {
        get => _cornerRadius;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            if (_cornerRadius == value)
                return;
            _cornerRadius = value;
            Owner?.OnEdgeChanged(this);
        }
    }
```

- [ ] **Step 4: Honour them when routing and painting**

In `PathFor`, the `EdgeRouteContext` construction becomes:

```csharp
        var context = new EdgeRouteContext(
            sourceEnd.Value.Point,
            sourceEnd.Value.Side,
            targetEnd.Value.Point,
            targetEnd.Value.Side,
            BorderRadius: edge.CornerRadius
        );
```

In `PaintEdge`, replace `ctx.StrokePath(geometry, color, width);` with:

```csharp
        var dash = GraphDashStyles.Resolve(edge.Dash, edge.CustomDash);
        if (dash.Equals(DashStyle.Solid))
            ctx.StrokePath(geometry, color, width);
        else
            ctx.StrokePath(geometry, color, width, dash);
```

In `RecordingDrawingContext`, add `public List<DashStyle> Dashes { get; } = [];` beside `Texts` and implement the dashed overload explicitly:

```csharp
    public void StrokePath(IPathBuilder path, Color color, float thickness, in DashStyle dash, int lineCap = 0, int lineJoin = 0)
    {
        Dashes.Add(dash);
        RecordPath("StrokePath", path, color, thickness);
    }
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphEdgeStyleTests|FullyQualifiedName~NodeGraphSmoothStep"`
Expected: all pass.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdge.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs tests/Darkraise.Tests/Win32UI/RecordingDrawingContext.cs tests/Darkraise.Tests/Win32UI/NodeGraphEdgeStyleTests.cs
git commit -m "feat(nodegraph): add edge dash and corner radius"
```

---

### Task 12: The extended marker set

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphMarker.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeDecoration.cs` (`PaintMarker`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphMarkerTests.cs`

**Interfaces:**
- Consumes: `MarkerPlacement`, `IDrawingContext` path and ellipse primitives, `Tokens.SurfaceSunken`.
- Produces: `GraphMarker { None, Arrow, ArrowClosed, ArrowOpen, TriangleHollow, DiamondFilled, DiamondHollow, Circle, CircleHollow, Bar, CrowsFoot, Square }`; every marker's size scales by `thickness / 2f`, so a 2-unit stroke keeps today's 10 × 5 arrow exactly.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 2 = 3

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphMarkerTests
{
    public NodeGraphMarkerTests() => ThemeManager.Initialize();

    private static (NodeGraph Graph, GraphEdge Edge) Edge(GraphMarker end, float strokeWidth = 2f)
    {
        var graph = NodeGraphEdgeStyleTests.TwoNodes();
        var edge = graph.Edges["e"]!;
        edge.MarkerEnd = end;
        edge.StrokeWidth = strokeWidth;
        return (graph, edge);
    }

    private static RecordingDrawingContext Paint(NodeGraph graph)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);
        return ctx;
    }

    [Theory]
    [InlineData(GraphMarker.ArrowOpen)]
    [InlineData(GraphMarker.TriangleHollow)]
    [InlineData(GraphMarker.DiamondFilled)]
    [InlineData(GraphMarker.DiamondHollow)]
    [InlineData(GraphMarker.Circle)]
    [InlineData(GraphMarker.CircleHollow)]
    [InlineData(GraphMarker.Bar)]
    [InlineData(GraphMarker.CrowsFoot)]
    [InlineData(GraphMarker.Square)]
    public void EveryMarkerPaintsSomethingBeyondTheLine(GraphMarker marker)
    {
        var (plain, _) = Edge(GraphMarker.None);
        var (marked, _) = Edge(marker);
        Assert.True(Paint(marked).Rects.Count > Paint(plain).Rects.Count, $"{marker} painted nothing");
    }

    [Fact]
    public void HollowMarkersFillWithTheCanvasColour()
    {
        var (graph, _) = Edge(GraphMarker.TriangleHollow);
        var ctx = Paint(graph);
        Assert.Contains(ctx.Rects, r => r.Op == "FillPath" && r.Color == ThemeManager.Current.SurfaceSunken);
    }

    [Fact]
    public void MarkerSizeScalesWithStrokeWidth()
    {
        var (thin, _) = Edge(GraphMarker.ArrowClosed, 2f);
        var (thick, _) = Edge(GraphMarker.ArrowClosed, 4f);
        float thinW = Paint(thin).Rects.Where(r => r.Op == "FillPath").Max(r => MathF.Max(r.W, r.H));
        float thickW = Paint(thick).Rects.Where(r => r.Op == "FillPath").Max(r => MathF.Max(r.W, r.H));
        Assert.Equal(thinW * 2f, thickW, 1);
    }

    [Fact]
    public void TheDefaultWidthKeepsTheOriginalArrowSize()
    {
        var (graph, edge) = Edge(GraphMarker.ArrowClosed, 2f);
        var placement = graph.MarkerPlacementForTests(edge, atEnd: true)!.Value;
        var ctx = Paint(graph);
        var head = ctx.Rects.Where(r => r.Op == "FillPath").OrderByDescending(r => r.Sequence).First();
        // A 10-long, 10-wide arrowhead on a diagonal edge spans at most ~14 in either axis.
        Assert.InRange(MathF.Max(head.W, head.H), 8f, 15f);
        Assert.NotEqual(0f, placement.AngleRadians);
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphMarkerTests"`
Expected: build errors — the new enum members do not exist.

- [ ] **Step 3: Extend the enum**

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>
/// A marker at an edge end. The first three are xyflow's; the rest are the UML, BPMN and ER
/// terminals a diagramming canvas needs. Hollow markers fill with the canvas colour so the line
/// does not show through them.
/// </summary>
public enum GraphMarker
{
    None,
    Arrow,
    ArrowClosed,
    ArrowOpen,
    TriangleHollow,
    DiamondFilled,
    DiamondHollow,
    Circle,
    CircleHollow,
    Bar,
    CrowsFoot,
    Square,
}
```

- [ ] **Step 4: Rewrite `PaintMarker`**

Replace the whole `PaintMarker` method in `NodeGraph.EdgeDecoration.cs` with:

```csharp
    [ThemeExempt("the stroke width the marker constants were drawn for; markers scale relative to it")]
    private const float MarkerReferenceWidth = 2f;

    private void PaintMarker(IDrawingContext ctx, GraphEdge edge, bool atEnd, Color color, float thickness)
    {
        if (MarkerPlacement(edge, atEnd) is not { } placement)
            return;

        var (tip, angle) = placement;
        float cos = MathF.Cos(angle);
        float sin = MathF.Sin(angle);

        // Every dimension scales with the stroke, so a heavier line gets a proportionally larger
        // head instead of a thin tip on a fat line. The reference width keeps the default size.
        float scale = thickness / MarkerReferenceWidth;
        float length = MarkerLength * scale;
        float half = MarkerHalfWidth * scale;

        GraphPoint Back(float distance) => new(tip.X - cos * distance, tip.Y - sin * distance);
        GraphPoint Across(GraphPoint at, float offset) => new(at.X - sin * offset, at.Y + cos * offset);

        var marker = atEnd ? edge.MarkerEnd : edge.MarkerStart;
        var baseCentre = Back(length);
        var left = Across(baseCentre, half);
        var right = Across(baseCentre, -half);

        switch (marker)
        {
            case GraphMarker.Arrow:
                ctx.DrawLine(left.X, left.Y, tip.X, tip.Y, color, thickness);
                ctx.DrawLine(right.X, right.Y, tip.X, tip.Y, color, thickness);
                return;

            case GraphMarker.ArrowOpen:
            {
                var farBase = Back(length * 1.4f);
                var l = Across(farBase, half);
                var r = Across(farBase, -half);
                ctx.DrawLine(l.X, l.Y, tip.X, tip.Y, color, thickness);
                ctx.DrawLine(r.X, r.Y, tip.X, tip.Y, color, thickness);
                return;
            }

            case GraphMarker.ArrowClosed:
                FillPolygon(ctx, color, tip, left, right);
                return;

            case GraphMarker.TriangleHollow:
                FillPolygon(ctx, Tokens.SurfaceSunken, tip, left, right);
                StrokePolygon(ctx, color, thickness, tip, left, right);
                return;

            case GraphMarker.DiamondFilled:
            case GraphMarker.DiamondHollow:
            {
                var back = Back(length * 2f);
                if (marker == GraphMarker.DiamondFilled)
                {
                    FillPolygon(ctx, color, tip, left, back, right);
                }
                else
                {
                    FillPolygon(ctx, Tokens.SurfaceSunken, tip, left, back, right);
                    StrokePolygon(ctx, color, thickness, tip, left, back, right);
                }
                return;
            }

            case GraphMarker.Circle:
            case GraphMarker.CircleHollow:
            {
                var centre = Back(half);
                if (marker == GraphMarker.Circle)
                {
                    ctx.FillEllipse(centre.X - half, centre.Y - half, half * 2f, half * 2f, color);
                }
                else
                {
                    ctx.FillEllipse(centre.X - half, centre.Y - half, half * 2f, half * 2f, Tokens.SurfaceSunken);
                    ctx.DrawEllipse(centre.X - half, centre.Y - half, half * 2f, half * 2f, color, thickness);
                }
                return;
            }

            case GraphMarker.Bar:
            {
                var at = Back(thickness);
                var l = Across(at, half);
                var r = Across(at, -half);
                ctx.DrawLine(l.X, l.Y, r.X, r.Y, color, thickness);
                return;
            }

            case GraphMarker.CrowsFoot:
            {
                var l = Across(tip, half);
                var r = Across(tip, -half);
                ctx.DrawLine(baseCentre.X, baseCentre.Y, l.X, l.Y, color, thickness);
                ctx.DrawLine(baseCentre.X, baseCentre.Y, r.X, r.Y, color, thickness);
                ctx.DrawLine(baseCentre.X, baseCentre.Y, tip.X, tip.Y, color, thickness);
                return;
            }

            case GraphMarker.Square:
            {
                var near = Back(0f);
                var far = Back(half * 2f);
                FillPolygon(ctx, color, Across(near, half), Across(near, -half), Across(far, -half), Across(far, half));
                return;
            }
        }
    }

    private static void FillPolygon(IDrawingContext ctx, Color color, params GraphPoint[] points)
    {
        using var path = ctx.CreatePath();
        path.MoveTo(points[0].X, points[0].Y);
        for (int i = 1; i < points.Length; i++)
            path.LineTo(points[i].X, points[i].Y);
        path.CloseFigure();
        ctx.FillPath(path, color);
    }

    private static void StrokePolygon(IDrawingContext ctx, Color color, float thickness, params GraphPoint[] points)
    {
        using var path = ctx.CreatePath();
        path.MoveTo(points[0].X, points[0].Y);
        for (int i = 1; i < points.Length; i++)
            path.LineTo(points[i].X, points[i].Y);
        path.CloseFigure();
        ctx.StrokePath(path, color, thickness);
    }
```

`Tokens` here is the `Control` instance accessor, available because `NodeGraph` is a `Control`.

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphMarker|FullyQualifiedName~NodeGraphEdgeDecoration|FullyQualifiedName~NodeGraphLabel"`
Expected: all pass, including every pre-existing marker test (the `Arrow`/`ArrowClosed` geometry at width 2 is unchanged).

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/GraphMarker.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeDecoration.cs tests/Darkraise.Tests/Win32UI/NodeGraphMarkerTests.cs
git commit -m "feat(nodegraph): add UML, BPMN and ER edge markers"
```

---

### Task 13: Waypoints in the model and the routers

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphPointCollection.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdge.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/IEdgeRouter.cs` (`EdgeRouteContext`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/StraightEdgeRouter.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/SmoothStepEdgeRouter.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs` (`PathFor`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Perimeter.cs` (`AimPointFor`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphWaypointTests.cs`

**Interfaces:**
- Consumes: `EdgePath`, `EdgeSegment`, `SmoothStepEdgeRouter.Emit`, `EndpointFor`.
- Produces: `GraphPointCollection : Collection<GraphPoint>` notifying its edge; `GraphEdge.Waypoints : GraphPointCollection`; `EdgeRouteContext.Waypoints : IReadOnlyList<GraphPoint>?` (default null); `Straight`, `Step`, `SmoothStep` route through waypoints; `Bezier`/`SimpleBezier` ignore them; a perimeter end aims at its nearest waypoint.

**Implementer:** dcc-superpower-companions:impl-opus-low
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphWaypointTests
{
    public NodeGraphWaypointTests() => ThemeManager.Initialize();

    private static EdgeRouteContext LeftToRight(params GraphPoint[] waypoints) =>
        new(new GraphPoint(0f, 0f), HandleSide.Right, new GraphPoint(300f, 200f), HandleSide.Left, Waypoints: waypoints);

    [Fact]
    public void StraightRoutesThroughEveryWaypointInOrder()
    {
        var path = StraightEdgeRouter.Instance.Route(LeftToRight(new GraphPoint(100f, 0f), new GraphPoint(100f, 200f)));
        var points = path.Segments.Select(s => s.To).ToArray();
        Assert.Equal([new GraphPoint(0f, 0f), new GraphPoint(100f, 0f), new GraphPoint(100f, 200f), new GraphPoint(300f, 200f)], points);
    }

    [Fact]
    public void StepBendsOrthogonallyAtEachWaypoint()
    {
        var path = StepEdgeRouter.Instance.Route(LeftToRight(new GraphPoint(150f, 100f)));
        var points = path.Segments.Select(s => s.To).ToList();
        Assert.Contains(new GraphPoint(150f, 100f), points);
        for (int i = 1; i < points.Count; i++)
            Assert.True(MathF.Abs(points[i].X - points[i - 1].X) < 0.001f || MathF.Abs(points[i].Y - points[i - 1].Y) < 0.001f, "a step segment must be axis-aligned");
    }

    [Fact]
    public void SmoothStepFilletsTheWaypointBends()
    {
        var path = SmoothStepEdgeRouter.Instance.Route(LeftToRight(new GraphPoint(150f, 100f)));
        Assert.True(path.Segments.Count(s => s.Kind == EdgeSegmentKind.ArcTo) >= 2);
    }

    [Fact]
    public void BezierIgnoresWaypoints()
    {
        var with = BezierEdgeRouter.Instance.Route(LeftToRight(new GraphPoint(150f, 100f)));
        var without = BezierEdgeRouter.Instance.Route(LeftToRight());
        Assert.Equal(without.Segments.Count, with.Segments.Count);
        Assert.Equal(without.Segments[1].Control1, with.Segments[1].Control1);
    }

    [Fact]
    public void NoWaypointsRoutesExactlyAsBefore()
    {
        var path = StraightEdgeRouter.Instance.Route(LeftToRight());
        Assert.Equal(2, path.Segments.Count);
    }

    [Fact]
    public void ChangingWaypointsReroutesTheEdge()
    {
        var graph = NodeGraphEdgeStyleTests.TwoNodes();
        var edge = graph.Edges["e"]!;
        _ = graph.PathFor(edge);
        int rebuilds = graph.EdgeGeometryRebuildCountForTests;

        edge.Waypoints.Add(new GraphPoint(150f, 20f));
        var path = graph.PathFor(edge)!;

        Assert.Equal(rebuilds + 1, graph.EdgeGeometryRebuildCountForTests);
        Assert.Contains(path.Segments, s => s.To == new GraphPoint(150f, 20f));
    }

    [Fact]
    public void APerimeterEndAimsAtTheNearestWaypoint()
    {
        var graph = new NodeGraph { Width = 800, Height = 600, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Nodes.Add(new GraphNode { Id = "a", Type = "shape", Shape = GraphShape.Rectangle, EdgeAttachment = EdgeAttachment.Perimeter, X = 0f, Y = 0f, Width = 100f, Height = 100f });
        graph.Nodes.Add(new GraphNode { Id = "b", Type = "shape", Shape = GraphShape.Rectangle, EdgeAttachment = EdgeAttachment.Perimeter, X = 300f, Y = 0f, Width = 100f, Height = 100f });
        var edge = new GraphEdge { Id = "e", SourceId = "a", TargetId = "b", Routing = GraphEdgeRouting.Straight };
        graph.Edges.Add(edge);
        edge.Waypoints.Add(new GraphPoint(50f, 300f));   // straight below a's centre

        var start = graph.PathFor(edge)!.Segments[0].To;

        Assert.Equal(50f, start.X, 1);
        Assert.Equal(100f, start.Y, 1);   // a's bottom edge, not its right edge
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphWaypointTests"`
Expected: build errors on `Waypoints:` and `edge.Waypoints`.

- [ ] **Step 3: Add the collection and property**

`GraphPointCollection.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using System.Collections.ObjectModel;

/// <summary>
/// An edge's waypoints, in order from source to target. Every mutation reroutes the owning edge,
/// so a caller batching several changes should replace the list through <see cref="Replace"/>.
/// </summary>
public sealed class GraphPointCollection : Collection<GraphPoint>
{
    private readonly GraphEdge _owner;

    internal GraphPointCollection(GraphEdge owner) => _owner = owner;

    /// <summary>Swap the whole list with one notification.</summary>
    public void Replace(IEnumerable<GraphPoint> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        Items.Clear();
        foreach (var point in points)
            Items.Add(point);
        _owner.Owner?.OnEdgeChanged(_owner);
    }

    protected override void InsertItem(int index, GraphPoint item)
    {
        base.InsertItem(index, item);
        _owner.Owner?.OnEdgeChanged(_owner);
    }

    protected override void RemoveItem(int index)
    {
        base.RemoveItem(index);
        _owner.Owner?.OnEdgeChanged(_owner);
    }

    protected override void SetItem(int index, GraphPoint item)
    {
        base.SetItem(index, item);
        _owner.Owner?.OnEdgeChanged(_owner);
    }

    protected override void ClearItems()
    {
        base.ClearItems();
        _owner.Owner?.OnEdgeChanged(_owner);
    }
}
```

In `GraphEdge`, add a constructor-free initialiser after `CornerRadius`:

```csharp
    /// <summary>
    /// Bend points the polyline routers pass through, in graph coordinates. Absolute — they do not
    /// follow either node — which is the choice draw.io makes. Bezier routing ignores them.
    /// </summary>
    public GraphPointCollection Waypoints => _waypoints ??= new GraphPointCollection(this);

    private GraphPointCollection? _waypoints;
```

- [ ] **Step 4: Thread waypoints through the routers**

In `IEdgeRouter.cs`, add the parameter to `EdgeRouteContext`:

```csharp
public readonly record struct EdgeRouteContext(
    GraphPoint Source,
    HandleSide SourceSide,
    GraphPoint Target,
    HandleSide TargetSide,
    float Curvature = 0.25f,
    float BorderRadius = 5f,
    float Offset = 20f,
    IReadOnlyList<GraphPoint>? Waypoints = null
);
```

`StraightEdgeRouter.Route` becomes:

```csharp
    public EdgePath Route(in EdgeRouteContext context)
    {
        List<GraphPoint> points = [context.Source];
        if (context.Waypoints is { Count: > 0 } waypoints)
            points.AddRange(waypoints);
        points.Add(context.Target);

        var path = new EdgePath { LabelAnchor = Midpoint(points) };
        path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, points[0]));
        for (int i = 1; i < points.Count; i++)
            path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, points[i]));
        return path;
    }

    private static GraphPoint Midpoint(List<GraphPoint> points)
    {
        float total = 0f;
        for (int i = 1; i < points.Count; i++)
            total += Distance(points[i - 1], points[i]);
        float half = total / 2f, walked = 0f;
        for (int i = 1; i < points.Count; i++)
        {
            float segment = Distance(points[i - 1], points[i]);
            if (walked + segment >= half && segment > 0f)
            {
                float t = (half - walked) / segment;
                return new GraphPoint(points[i - 1].X + (points[i].X - points[i - 1].X) * t, points[i - 1].Y + (points[i].Y - points[i - 1].Y) * t);
            }
            walked += segment;
        }
        return points[^1];
    }

    private static float Distance(GraphPoint a, GraphPoint b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
```

In `SmoothStepEdgeRouter`, change `Polyline` to build through waypoints. Replace its body with:

```csharp
    private static List<GraphPoint> Polyline(in EdgeRouteContext context)
    {
        var s = context.Source;
        var t = context.Target;
        var sOff = Step(s, context.SourceSide, context.Offset);
        var tOff = Step(t, context.TargetSide, context.Offset);

        List<GraphPoint> points = [s, sOff];

        if (context.Waypoints is { Count: > 0 } waypoints)
        {
            // Each leg between consecutive control points is an L: horizontal first, then vertical,
            // so every waypoint is reached by axis-aligned runs and the fillet pass can round it.
            var previous = sOff;
            foreach (var waypoint in waypoints)
            {
                points.Add(new GraphPoint(waypoint.X, previous.Y));
                points.Add(waypoint);
                previous = waypoint;
            }

            points.Add(new GraphPoint(tOff.X, previous.Y));
            points.Add(tOff);
            points.Add(t);
            return Simplify(points);
        }

        bool horizontal = context.SourceSide is HandleSide.Left or HandleSide.Right;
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
```

The no-waypoint branch is the existing code verbatim, so existing smooth-step tests keep passing.

In `PathFor`, add `Waypoints: edge.Waypoints.Count > 0 ? edge.Waypoints : null` to the `EdgeRouteContext` construction.

In `NodeGraph.Perimeter.cs`, `AimPointFor` gains a waypoint check at the top:

```csharp
        if (edge.Waypoints.Count > 0)
            return atEnd ? edge.Waypoints[^1] : edge.Waypoints[0];
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphWaypoint|FullyQualifiedName~NodeGraphSmoothStep|FullyQualifiedName~NodeGraphBezier|FullyQualifiedName~NodeGraphPerimeter"`
Expected: all pass.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/GraphPointCollection.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdge.cs src/Darkraise.Win32UI/Controls/NodeGraph/IEdgeRouter.cs src/Darkraise.Win32UI/Controls/NodeGraph/StraightEdgeRouter.cs src/Darkraise.Win32UI/Controls/NodeGraph/SmoothStepEdgeRouter.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Perimeter.cs tests/Darkraise.Tests/Win32UI/NodeGraphWaypointTests.cs
git commit -m "feat(nodegraph): route edges through waypoints"
```

---

### Task 14: Waypoint editing gestures

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Waypoints.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs` (`InteractionMode`, `PressCanvas`, `OnMouseMove`, `OnMouseUp`, double-click)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs` (`OnPaintForeground`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraphEvents.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphWaypointTests.cs`

**Interfaces:**
- Consumes: `GraphEdge.Waypoints`, `EndpointFor`, `SnapToGrid`/`SnapGrid`, the interaction state machine, `ScreenToGraph`/`GraphToScreen`.
- Produces: `InteractionMode.DraggingWaypoint`; `internal (GraphEdge Edge, int Index, bool IsMidpoint)? WaypointGripAt(float screenX, float screenY)`; `public event EventHandler<GraphEdgeWaypointsEventArgs>? EdgeWaypointsChanged` with `GraphEdgeWaypointsEventArgs(GraphEdge edge, IReadOnlyList<GraphPoint> from, IReadOnlyList<GraphPoint> to)`; grips painted for selected edges in the foreground pass; test seams `WaypointGripAtForTests`, `OnMouseDoubleClickForTests`.

**Implementer:** dcc-superpower-companions:impl-opus-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Add the failing tests**

```csharp
    private static (NodeGraph Graph, GraphEdge Edge) SelectedStraightEdge()
    {
        var graph = NodeGraphEdgeStyleTests.TwoNodes();
        var edge = graph.Edges["e"]!;
        graph.SelectEdge(edge);
        return (graph, edge);
    }

    [Fact]
    public void ASelectedEdgeOffersAMidpointGrip()
    {
        var (graph, edge) = SelectedStraightEdge();
        // Straight edge from a's out handle (100,25) to b's in handle (300,225): midpoint (200,125).
        var grip = graph.WaypointGripAtForTests(200f, 125f);
        Assert.NotNull(grip);
        Assert.True(grip.Value.IsMidpoint);
        Assert.Same(edge, grip.Value.Edge);
    }

    [Fact]
    public void DraggingAMidpointGripInsertsAWaypointAndRaisesTheEvent()
    {
        var (graph, edge) = SelectedStraightEdge();
        GraphEdgeWaypointsEventArgs? raised = null;
        graph.EdgeWaypointsChanged += (_, e) => raised = e;

        graph.OnMouseDownForTests(Darkraise.Win32UI.Core.MouseButton.Left, 200, 125);
        graph.OnMouseMoveForTests(200, 60);
        graph.OnMouseUpForTests(Darkraise.Win32UI.Core.MouseButton.Left, 200, 60);

        var wp = Assert.Single(edge.Waypoints);
        Assert.Equal(200f, wp.X, 1);
        Assert.Equal(60f, wp.Y, 1);
        Assert.NotNull(raised);
        Assert.Empty(raised.From);
        Assert.Single(raised.To);
    }

    [Fact]
    public void DraggingAWaypointGripMovesIt()
    {
        var (graph, edge) = SelectedStraightEdge();
        edge.Waypoints.Add(new GraphPoint(200f, 60f));

        graph.OnMouseDownForTests(Darkraise.Win32UI.Core.MouseButton.Left, 200, 60);
        graph.OnMouseMoveForTests(220, 80);
        graph.OnMouseUpForTests(Darkraise.Win32UI.Core.MouseButton.Left, 220, 80);

        Assert.Equal(new GraphPoint(220f, 80f), edge.Waypoints[0]);
    }

    [Fact]
    public void DoubleClickingAWaypointRemovesIt()
    {
        var (graph, edge) = SelectedStraightEdge();
        edge.Waypoints.Add(new GraphPoint(200f, 60f));

        graph.OnMouseDoubleClickForTests(Darkraise.Win32UI.Core.MouseButton.Left, 200, 60);

        Assert.Empty(edge.Waypoints);
    }

    [Fact]
    public void GripsPaintOnlyForSelectedEdges()
    {
        var graph = NodeGraphEdgeStyleTests.TwoNodes();
        var edge = graph.Edges["e"]!;
        edge.Waypoints.Add(new GraphPoint(200f, 60f));
        var idle = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, idle, 800, 600);

        graph.SelectEdge(edge);
        var selected = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, selected, 800, 600);

        // One filled waypoint grip plus two hollow midpoint grips = three more ellipse fills.
        Assert.Equal(idle.Rects.Count(r => r.Op == "FillEllipse") + 3, selected.Rects.Count(r => r.Op == "FillEllipse"));
    }
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphWaypointTests"`
Expected: build errors on `WaypointGripAtForTests`, `EdgeWaypointsChanged`.

- [ ] **Step 3: Add the event args** to `NodeGraphEvents.cs`:

```csharp
/// <summary>An edge's waypoints were edited by a gesture. Carries both lists so a command stack can restore the previous one.</summary>
public sealed class GraphEdgeWaypointsEventArgs(GraphEdge edge, IReadOnlyList<GraphPoint> from, IReadOnlyList<GraphPoint> to) : EventArgs
{
    public GraphEdge Edge { get; } = edge;

    public IReadOnlyList<GraphPoint> From { get; } = from;

    public IReadOnlyList<GraphPoint> To { get; } = to;
}
```

- [ ] **Step 4: Write `NodeGraph.Waypoints.cs`**

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

public partial class NodeGraph
{
    [ThemeExempt("grip geometry in screen pixels, not themed chrome")]
    private const float WaypointGripRadius = 4f;

    [ThemeExempt("grip geometry in screen pixels, not themed chrome")]
    private const float WaypointGripHitRadius = 7f;

    private GraphEdge? _waypointEdge;

    private int _waypointIndex = -1;

    private GraphPoint[] _waypointsBefore = [];

    public event EventHandler<GraphEdgeWaypointsEventArgs>? EdgeWaypointsChanged;

    internal (GraphEdge Edge, int Index, bool IsMidpoint)? WaypointGripAtForTests(float screenX, float screenY) => WaypointGripAt(screenX, screenY);

    /// <summary>
    /// The control points a selected edge shows grips at: its two endpoints with the waypoints
    /// between them. Grips only make sense on polyline routers; a Bezier ignores waypoints, so it
    /// offers none.
    /// </summary>
    private List<GraphPoint>? ControlPoints(GraphEdge edge)
    {
        if (!edge.Selected || edge.Routing is GraphEdgeRouting.Bezier or GraphEdgeRouting.SimpleBezier)
            return null;

        var source = EndpointFor(edge, atEnd: false);
        var target = EndpointFor(edge, atEnd: true);
        if (source is null || target is null)
            return null;

        List<GraphPoint> points = [source.Value.Point];
        points.AddRange(edge.Waypoints);
        points.Add(target.Value.Point);
        return points;
    }

    /// <summary>A waypoint grip (filled) wins over a midpoint grip (hollow) when both are in reach.</summary>
    internal (GraphEdge Edge, int Index, bool IsMidpoint)? WaypointGripAt(float screenX, float screenY)
    {
        float hit = WaypointGripHitRadius / Viewport.Zoom;
        var p = ScreenToGraph(screenX, screenY);

        foreach (var edge in _selectedEdges)
        {
            if (ControlPoints(edge) is not { } points)
                continue;

            for (int i = 0; i < edge.Waypoints.Count; i++)
                if (Within(p, edge.Waypoints[i], hit))
                    return (edge, i, false);

            for (int i = 1; i < points.Count; i++)
            {
                var mid = new GraphPoint((points[i - 1].X + points[i].X) / 2f, (points[i - 1].Y + points[i].Y) / 2f);
                if (Within(p, mid, hit))
                    return (edge, i - 1, true);   // inserting at i-1 puts the new point between points[i-1] and points[i]
            }
        }

        return null;
    }

    private static bool Within(GraphPoint p, GraphPoint q, float radius) =>
        (p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y) <= radius * radius;

    private void BeginWaypointDrag(GraphEdge edge, int index, bool isMidpoint, int screenX, int screenY)
    {
        _waypointEdge = edge;
        _waypointsBefore = edge.Waypoints.ToArray();
        if (isMidpoint)
        {
            edge.Waypoints.Insert(index, ScreenToGraph(screenX, screenY));
            _waypointIndex = index;
        }
        else
        {
            _waypointIndex = index;
        }

        _gestureButton = Core.MouseButton.Left;
        _mode = InteractionMode.DraggingWaypoint;
        CaptureMouse();
    }

    private void UpdateWaypointDrag(int screenX, int screenY)
    {
        if (_waypointEdge is null || _waypointIndex < 0)
            return;

        var p = ScreenToGraph(screenX, screenY);
        if (SnapToGrid && SnapGrid.Width > 0 && SnapGrid.Height > 0)
            p = new GraphPoint(MathF.Round(p.X / SnapGrid.Width) * SnapGrid.Width, MathF.Round(p.Y / SnapGrid.Height) * SnapGrid.Height);

        _waypointEdge.Waypoints[_waypointIndex] = p;
    }

    private void CompleteWaypointDrag()
    {
        var edge = _waypointEdge;
        var before = _waypointsBefore;
        _waypointEdge = null;
        _waypointIndex = -1;
        _waypointsBefore = [];
        _mode = InteractionMode.None;
        ReleaseMouseCapture();

        if (edge is not null)
            EdgeWaypointsChanged?.Invoke(this, new GraphEdgeWaypointsEventArgs(edge, before, edge.Waypoints.ToArray()));
    }

    private bool RemoveWaypointAt(int screenX, int screenY)
    {
        if (WaypointGripAt(screenX, screenY) is not { IsMidpoint: false } grip)
            return false;

        var before = grip.Edge.Waypoints.ToArray();
        grip.Edge.Waypoints.RemoveAt(grip.Index);
        EdgeWaypointsChanged?.Invoke(this, new GraphEdgeWaypointsEventArgs(grip.Edge, before, grip.Edge.Waypoints.ToArray()));
        return true;
    }

    /// <summary>Paints in screen space, after the viewport transform is restored — grips keep a constant size.</summary>
    private void PaintWaypointGrips(IDrawingContext ctx)
    {
        foreach (var edge in _selectedEdges)
        {
            if (ControlPoints(edge) is not { } points)
                continue;

            for (int i = 1; i < points.Count; i++)
            {
                var mid = GraphToScreen((points[i - 1].X + points[i].X) / 2f, (points[i - 1].Y + points[i].Y) / 2f);
                ctx.FillEllipse(mid.X - WaypointGripRadius, mid.Y - WaypointGripRadius, WaypointGripRadius * 2f, WaypointGripRadius * 2f, Tokens.SurfaceRaised);
                ctx.DrawEllipse(mid.X - WaypointGripRadius, mid.Y - WaypointGripRadius, WaypointGripRadius * 2f, WaypointGripRadius * 2f, Tokens.Primary.Base, 1f);
            }

            foreach (var waypoint in edge.Waypoints)
            {
                var at = GraphToScreen(waypoint.X, waypoint.Y);
                ctx.FillEllipse(at.X - WaypointGripRadius, at.Y - WaypointGripRadius, WaypointGripRadius * 2f, WaypointGripRadius * 2f, Tokens.Primary.Base);
            }
        }
    }
}
```

`_selectedEdges` is the private list `NodeGraph.Selection.cs` keeps behind `SelectedEdges`; use its actual field name. `GraphToScreen` returns a struct with `X`/`Y` (it is used that way in `GraphNodeHost.SyncBounds`).

- [ ] **Step 5: Wire the state machine**

In `NodeGraph.Interaction.cs`:

1. Add `DraggingWaypoint,` to `InteractionMode`.
2. In `PressCanvas`, immediately after the `ReconnectTargetAt` branch (grips sit on the same selected edges and must win over `EdgeAt`):

```csharp
        if (Interactive && button == MouseButton.Left && WaypointGripAt(x, y) is { } grip)
        {
            BeginWaypointDrag(grip.Edge, grip.Index, grip.IsMidpoint, x, y);
            return;
        }
```

3. In `OnMouseMove`, before the `Resizing` branch:

```csharp
        if (_mode == InteractionMode.DraggingWaypoint)
        {
            UpdateWaypointDrag(x, y);
            return;
        }
```

4. In `OnMouseUp`, beside the `Resizing` completion branch (same button guard):

```csharp
        if (_mode == InteractionMode.DraggingWaypoint)
        {
            if (button != _gestureButton)
                return;
            CompleteWaypointDrag();
            return;
        }
```

5. Add the canvas double-click override and seam (the host already forwards its own double-clicks to `OnHostDoubleClicked`; this is for presses on blank canvas):

```csharp
    protected internal override void OnMouseDoubleClick(MouseButton button, int x, int y)
    {
        if (Interactive && button == MouseButton.Left && RemoveWaypointAt(x, y))
            return;
        base.OnMouseDoubleClick(button, x, y);
    }

    internal void OnMouseDoubleClickForTests(MouseButton button, int x, int y) => OnMouseDoubleClick(button, x, y);
```

6. Add the escape path: where `Escape` cancels a connection in `NodeGraph.Keyboard.cs`, also handle `DraggingWaypoint` by restoring `_waypointsBefore` through `_waypointEdge.Waypoints.Replace(_waypointsBefore)` and resetting state without raising the event.

In `NodeGraph.EdgeRendering.OnPaintForeground`, change the early return so grips paint too, and call the painter:

```csharp
        bool hasGrips = _selectedEdges.Count > 0;
        if (!connecting && !_marqueeActive && !hasGrips)
            return;
        ...
        if (hasGrips)
            PaintWaypointGrips(ctx);
```

placed after the marquee block and before `ctx.RestoreState(state)`.

- [ ] **Step 6: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraph"`
Expected: every NodeGraph test passes. The reconnect suite is the one most likely to interact: a reconnect grip and a midpoint grip never coincide because the midpoint is half an edge away from either endpoint.

- [ ] **Step 7: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Waypoints.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Keyboard.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraphEvents.cs tests/Darkraise.Tests/Win32UI/NodeGraphWaypointTests.cs
git commit -m "feat(nodegraph): edit waypoints with grips"
```

---

### Task 15: JSON schema version 3

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Json.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphJsonV3Tests.cs`

**Interfaces:**
- Consumes: every model addition from Tasks 1–13.
- Produces: `JsonSchemaVersion = 3`; node keys `shape`, `edgeAttachment`, `style` (object: `fill`, `stroke`, `strokeWidth`, `dash`, `customDash` as `[len, gap, offset]`, `cornerRadius`, `textColor`, `fontSize`, `labelPlacement`), `shapeData` (object: `compartments`, `stereotype`, `eventIcon`, `taskMarker`); edge keys `dash`, `customDash`, `cornerRadius`, `waypoints` (`[{x,y}]`). Every key optional; version 1 and 2 documents load unchanged.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphJsonV3Tests
{
    public NodeGraphJsonV3Tests() => ThemeManager.Initialize();

    private const string VersionTwoDocument = """
        {"version":2,"viewport":{"x":0,"y":0,"zoom":1},
         "nodes":[{"id":"a","type":"default","x":0,"y":0,"width":100,"height":50,"handles":[]},
                  {"id":"b","type":"default","x":200,"y":0,"width":100,"height":50,"parentId":"a","handles":[]}],
         "edges":[{"id":"e","source":"a","target":"b","routing":"Bezier","markerStart":"None","markerEnd":"Arrow","strokeWidth":2}],
         "annotations":[]}
        """;

    private const string VersionOneDocument = """
        {"version":1,"nodes":[{"id":"a","type":"default","x":0,"y":0}],"edges":[]}
        """;

    [Fact]
    public void WritesVersionThree()
    {
        var graph = new NodeGraph();
        Assert.Contains("\"version\":3", graph.ToJson());
    }

    [Theory]
    [InlineData(VersionOneDocument, 1)]
    [InlineData(VersionTwoDocument, 2)]
    public void OlderDocumentsStillLoad(string json, int nodes)
    {
        var graph = new NodeGraph();
        graph.LoadJson(json);
        Assert.Equal(nodes, graph.Nodes.Count);
        Assert.Null(graph.Nodes["a"]!.Shape);
        Assert.Equal(EdgeAttachment.Fixed, graph.Nodes["a"]!.EdgeAttachment);
    }

    [Fact]
    public void ShapeStyleAndDataRoundTrip()
    {
        var graph = new NodeGraph();
        var node = new GraphNode
        {
            Id = "s",
            Type = "shape",
            Shape = GraphShape.UmlClass,
            EdgeAttachment = EdgeAttachment.Perimeter,
            Width = 160f,
            Height = 120f,
        };
        node.Style.Fill = new Color(10, 20, 30);
        node.Style.Dash = GraphDash.Custom;
        node.Style.CustomDash = DashStyle.Dash(5f, 2f, 1f);
        node.Style.LabelPlacement = LabelPlacement.Below;
        node.Style.FontSize = 13f;
        node.ShapeData = new GraphShapeData
        {
            Compartments = new[] { new[] { "+ id" }, new[] { "+ Save()" } },
            Stereotype = "entity",
            EventIcon = BpmnEventIcon.Timer,
            TaskMarker = BpmnTaskMarker.User,
        };
        graph.Nodes.Add(node);

        var loaded = new NodeGraph();
        loaded.LoadJson(graph.ToJson());
        var back = loaded.Nodes["s"]!;

        Assert.Equal(GraphShape.UmlClass, back.Shape);
        Assert.Equal(EdgeAttachment.Perimeter, back.EdgeAttachment);
        Assert.Equal(new Color(10, 20, 30), back.Style.Fill);
        Assert.Equal(GraphDash.Custom, back.Style.Dash);
        Assert.Equal(DashStyle.Dash(5f, 2f, 1f), back.Style.CustomDash);
        Assert.Equal(LabelPlacement.Below, back.Style.LabelPlacement);
        Assert.Equal(13f, back.Style.FontSize);
        Assert.Equal(2, back.ShapeData!.Compartments.Count);
        Assert.Equal("+ Save()", back.ShapeData.Compartments[1][0]);
        Assert.Equal("entity", back.ShapeData.Stereotype);
        Assert.Equal(BpmnEventIcon.Timer, back.ShapeData.EventIcon);
        Assert.Equal(BpmnTaskMarker.User, back.ShapeData.TaskMarker);
    }

    [Fact]
    public void EdgeDashCornerRadiusAndWaypointsRoundTrip()
    {
        var graph = new NodeGraph();
        graph.Nodes.Add(new GraphNode { Id = "a" });
        graph.Nodes.Add(new GraphNode { Id = "b" });
        var edge = new GraphEdge { Id = "e", SourceId = "a", TargetId = "b", Dash = GraphDash.Dotted, CornerRadius = 12f, Routing = GraphEdgeRouting.SmoothStep };
        graph.Edges.Add(edge);
        edge.Waypoints.Add(new GraphPoint(50f, 60f));
        edge.Waypoints.Add(new GraphPoint(70f, 80f));

        var loaded = new NodeGraph();
        loaded.LoadJson(graph.ToJson());
        var back = loaded.Edges["e"]!;

        Assert.Equal(GraphDash.Dotted, back.Dash);
        Assert.Equal(12f, back.CornerRadius);
        Assert.Equal([new GraphPoint(50f, 60f), new GraphPoint(70f, 80f)], back.Waypoints.ToArray());
    }

    [Fact]
    public void AnUnstyledNodeWritesNoStyleKeys()
    {
        var graph = new NodeGraph();
        graph.Nodes.Add(new GraphNode { Id = "a" });
        string json = graph.ToJson();
        Assert.DoesNotContain("\"style\"", json);
        Assert.DoesNotContain("\"shape\"", json);
        Assert.DoesNotContain("\"waypoints\"", json);
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphJsonV3Tests"`
Expected: `WritesVersionThree` and the round-trip tests fail.

- [ ] **Step 3: Bump the version and write the new keys**

Change `JsonSchemaVersion` to 3 and its doc comment to: "Version 3 added shapes (`shape`, `style`, `shapeData`, `edgeAttachment`) and edge styling (`dash`, `customDash`, `cornerRadius`, `waypoints`). All optional, so versions 1 and 2 load unchanged."

In `WriteNode`, after `minHeight`:

```csharp
        if (node.Shape is { } shape)
            writer.WriteString("shape", shape.ToString());
        if (node.EdgeAttachment != EdgeAttachment.Fixed)
            writer.WriteString("edgeAttachment", node.EdgeAttachment.ToString());
        WriteStyle(writer, node.Style);
        if (node.ShapeData is { } data)
            WriteShapeData(writer, data);
```

New helpers in the same file:

```csharp
    private static bool IsDefault(GraphNodeStyle s) =>
        s.Fill is null && s.Stroke is null && s.StrokeWidth is null && s.Dash == GraphDash.Solid && s.CustomDash is null
        && s.CornerRadius is null && s.TextColor is null && s.FontSize is null && s.LabelPlacement == LabelPlacement.Inside;

    private static void WriteStyle(Utf8JsonWriter writer, GraphNodeStyle style)
    {
        if (IsDefault(style))
            return;

        writer.WriteStartObject("style");
        if (style.Fill is { } fill)
            writer.WriteString("fill", ToHex(fill));
        if (style.Stroke is { } stroke)
            writer.WriteString("stroke", ToHex(stroke));
        if (style.StrokeWidth is { } strokeWidth)
            writer.WriteNumber("strokeWidth", strokeWidth);
        if (style.Dash != GraphDash.Solid)
            writer.WriteString("dash", style.Dash.ToString());
        if (style.CustomDash is { } custom)
            WriteDash(writer, "customDash", custom);
        if (style.CornerRadius is { } radius)
            writer.WriteNumber("cornerRadius", radius);
        if (style.TextColor is { } text)
            writer.WriteString("textColor", ToHex(text));
        if (style.FontSize is { } font)
            writer.WriteNumber("fontSize", font);
        if (style.LabelPlacement != LabelPlacement.Inside)
            writer.WriteString("labelPlacement", style.LabelPlacement.ToString());
        writer.WriteEndObject();
    }

    private static void WriteShapeData(Utf8JsonWriter writer, GraphShapeData data)
    {
        writer.WriteStartObject("shapeData");
        writer.WriteStartArray("compartments");
        foreach (var compartment in data.Compartments)
        {
            writer.WriteStartArray();
            foreach (string line in compartment)
                writer.WriteStringValue(line);
            writer.WriteEndArray();
        }
        writer.WriteEndArray();
        if (data.Stereotype is { } stereotype)
            writer.WriteString("stereotype", stereotype);
        if (data.EventIcon != BpmnEventIcon.None)
            writer.WriteString("eventIcon", data.EventIcon.ToString());
        if (data.TaskMarker != BpmnTaskMarker.None)
            writer.WriteString("taskMarker", data.TaskMarker.ToString());
        writer.WriteEndObject();
    }

    /// <summary>A dash travels as [dash, gap, offset]; the pattern is internal to DashStyle, so the
    /// writer re-derives it through the public factory's two lengths.</summary>
    private static void WriteDash(Utf8JsonWriter writer, string name, DashStyle dash)
    {
        var (length, gap, offset) = dash.Describe();
        writer.WriteStartArray(name);
        writer.WriteNumberValue(length);
        writer.WriteNumberValue(gap);
        writer.WriteNumberValue(offset);
        writer.WriteEndArray();
    }
```

`DashStyle.Describe()` does not exist yet: add to `Graphics/DashStyle.cs` a `public (float Dash, float Gap, float Offset) Describe()` returning `(_pattern?[0] ?? 0f, _pattern?.Length > 1 ? _pattern[1] : 0f, Offset)` — the two-length form is the only one `GraphDashStyles` and this writer produce.

In `WriteEdge`, after `strokeWidth`:

```csharp
        if (edge.Dash != GraphDash.Solid)
            writer.WriteString("dash", edge.Dash.ToString());
        if (edge.CustomDash is { } customDash)
            WriteDash(writer, "customDash", customDash);
        if (edge.CornerRadius != 5f)
            writer.WriteNumber("cornerRadius", edge.CornerRadius);
        if (edge.Waypoints.Count > 0)
        {
            writer.WriteStartArray("waypoints");
            foreach (var point in edge.Waypoints)
            {
                writer.WriteStartObject();
                writer.WriteNumber("x", point.X);
                writer.WriteNumber("y", point.Y);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }
```

- [ ] **Step 4: Read them back**

In `ReadNodes`, after the handles loop:

```csharp
            node.Shape = OptionalString(element, "shape") is { } shapeName ? ParseEnum(shapeName, GraphShape.Rectangle) : null;
            node.EdgeAttachment = ParseEnum(OptionalString(element, "edgeAttachment"), EdgeAttachment.Fixed);
            if (element.TryGetProperty("style", out var style) && style.ValueKind == JsonValueKind.Object)
                ReadStyle(style, node.Style);
            if (element.TryGetProperty("shapeData", out var data) && data.ValueKind == JsonValueKind.Object)
                node.ShapeData = ReadShapeData(data);
```

with:

```csharp
    private static void ReadStyle(JsonElement element, GraphNodeStyle style)
    {
        style.Fill = ParseColor(OptionalString(element, "fill"));
        style.Stroke = ParseColor(OptionalString(element, "stroke"));
        style.StrokeWidth = OptionalSingle(element, "strokeWidth");
        style.Dash = ParseEnum(OptionalString(element, "dash"), GraphDash.Solid);
        style.CustomDash = ReadDash(element, "customDash");
        style.CornerRadius = OptionalSingle(element, "cornerRadius");
        style.TextColor = ParseColor(OptionalString(element, "textColor"));
        style.FontSize = OptionalSingle(element, "fontSize");
        style.LabelPlacement = ParseEnum(OptionalString(element, "labelPlacement"), LabelPlacement.Inside);
    }

    private static GraphShapeData ReadShapeData(JsonElement element)
    {
        var data = new GraphShapeData
        {
            Stereotype = OptionalString(element, "stereotype"),
            EventIcon = ParseEnum(OptionalString(element, "eventIcon"), BpmnEventIcon.None),
            TaskMarker = ParseEnum(OptionalString(element, "taskMarker"), BpmnTaskMarker.None),
        };

        if (element.TryGetProperty("compartments", out var compartments) && compartments.ValueKind == JsonValueKind.Array)
            data.Compartments = compartments
                .EnumerateArray()
                .Select(c => (IReadOnlyList<string>)c.EnumerateArray().Select(l => l.GetString() ?? "").ToArray())
                .ToArray();

        return data;
    }

    private static DashStyle? ReadDash(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var array) || array.ValueKind != JsonValueKind.Array || array.GetArrayLength() < 2)
            return null;

        float length = array[0].GetSingle();
        float gap = array[1].GetSingle();
        float offset = array.GetArrayLength() > 2 ? array[2].GetSingle() : 0f;
        return DashStyle.Dash(length, gap, offset);
    }
```

In `ReadEdges`, the object initialiser gains `Dash = ParseEnum(OptionalString(element, "dash"), GraphDash.Solid), CustomDash = ReadDash(element, "customDash"), CornerRadius = OptionalSingle(element, "cornerRadius") ?? 5f,` and after constructing each edge:

```csharp
            if (element.TryGetProperty("waypoints", out var waypoints) && waypoints.ValueKind == JsonValueKind.Array)
                foreach (var point in waypoints.EnumerateArray())
                    edge.Waypoints.Add(new GraphPoint(OptionalSingle(point, "x") ?? 0f, OptionalSingle(point, "y") ?? 0f));
```

(rewrite the `edges.Add(new GraphEdge { ... })` expression as `var edge = new GraphEdge { ... }; ...; edges.Add(edge);`). A detached edge's `Waypoints.Add` finds `Owner` null and notifies nothing, which is correct before the edge joins a graph.

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphJson"`
Expected: the new suite and the existing `NodeGraphJsonTests` / `NodeGraphAnnotationJsonTests` all pass (existing tests that assert `"version":2` must be updated to 3 — that is the only expected edit to them).

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Json.cs src/Darkraise.Win32UI/Graphics/DashStyle.cs tests/Darkraise.Tests/Win32UI/NodeGraphJsonV3Tests.cs tests/Darkraise.Tests/Win32UI/NodeGraphJsonTests.cs
git commit -m "feat(nodegraph): serialize shapes and edge styling"
```

---

### Task 16: Builder helpers and the three demo diagrams

**Files:**
- Modify: `src/Darkraise.Win32UI/Builder/NodeGraphBuilder.cs`
- Create: `src/Darkraise.Win32UI/Builder/GraphNodeShapeExtensions.cs`
- Modify: `samples/Darkraise.Win32UIDemo/Demos/NodeGraphDemos.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphBuilderShapeTests.cs`

**Interfaces:**
- Consumes: everything above.
- Produces: extension methods on `GraphNode` — `Shape(GraphShape)`, `Style(Action<GraphNodeStyle>)`, `ShapeData(Action<GraphShapeData>)`, `Perimeter()` — and on `GraphEdge` — `Dash(GraphDash, DashStyle? custom = null)`, `Markers(GraphMarker start, GraphMarker end)`, `Waypoints(params GraphPoint[])`, `CornerRadius(float)`; each returns its receiver so `.Node(new GraphNode { ... }.Shape(...).Perimeter())` reads fluently. `NodeGraphBuilder.ShapeNode(string id, GraphShape shape, string label, float x, float y)` adds a perimeter shape node in one call. Demo entries "Flowchart", "UML class diagram", "BPMN process".

**Implementer:** dcc-superpower-companions:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphBuilderShapeTests
{
    public NodeGraphBuilderShapeTests() => ThemeManager.Initialize();

    [Fact]
    public void ShapeNodeAddsAPerimeterShape()
    {
        var graph = View.NodeGraph().ShapeNode("d", GraphShape.Diamond, "Ok?", 10f, 20f).Build();
        var node = graph.Nodes["d"]!;
        Assert.Equal("shape", node.Type);
        Assert.Equal(GraphShape.Diamond, node.Shape);
        Assert.Equal(EdgeAttachment.Perimeter, node.EdgeAttachment);
        Assert.Equal("Ok?", node.Label);
        Assert.Equal(10f, node.X);
    }

    [Fact]
    public void ExtensionsReturnTheirReceiver()
    {
        var node = new GraphNode { Id = "n", Type = "shape" }.Shape(GraphShape.Cloud).Style(s => s.Dash = GraphDash.Dashed).Perimeter();
        Assert.Equal(GraphShape.Cloud, node.Shape);
        Assert.Equal(GraphDash.Dashed, node.Style.Dash);

        var edge = new GraphEdge { SourceId = "a", TargetId = "b" }.Dash(GraphDash.Dotted).Markers(GraphMarker.None, GraphMarker.TriangleHollow).Waypoints(new GraphPoint(1f, 2f)).CornerRadius(9f);
        Assert.Equal(GraphDash.Dotted, edge.Dash);
        Assert.Equal(GraphMarker.TriangleHollow, edge.MarkerEnd);
        Assert.Single(edge.Waypoints);
        Assert.Equal(9f, edge.CornerRadius);
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphBuilderShapeTests"`
Expected: build errors on the extension methods.

- [ ] **Step 3: Write the extensions and builder method**

`Builder/GraphNodeShapeExtensions.cs`:

```csharp
namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

/// <summary>Fluent setters so a shape node or a styled edge reads as one expression inside <see cref="NodeGraphBuilder"/>.</summary>
public static class GraphNodeShapeExtensions
{
    public static GraphNode Shape(this GraphNode node, GraphShape shape)
    {
        node.Shape = shape;
        return node;
    }

    public static GraphNode Style(this GraphNode node, Action<GraphNodeStyle> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(node.Style);
        return node;
    }

    public static GraphNode ShapeData(this GraphNode node, Action<GraphShapeData> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        node.ShapeData ??= new GraphShapeData();
        configure(node.ShapeData);
        return node;
    }

    public static GraphNode Perimeter(this GraphNode node)
    {
        node.EdgeAttachment = EdgeAttachment.Perimeter;
        return node;
    }

    public static GraphEdge Dash(this GraphEdge edge, GraphDash dash, DashStyle? custom = null)
    {
        edge.Dash = dash;
        edge.CustomDash = custom;
        return edge;
    }

    public static GraphEdge Markers(this GraphEdge edge, GraphMarker start, GraphMarker end)
    {
        edge.MarkerStart = start;
        edge.MarkerEnd = end;
        return edge;
    }

    public static GraphEdge Waypoints(this GraphEdge edge, params GraphPoint[] points)
    {
        edge.Waypoints.Replace(points);
        return edge;
    }

    public static GraphEdge CornerRadius(this GraphEdge edge, float radius)
    {
        edge.CornerRadius = radius;
        return edge;
    }
}
```

In `NodeGraphBuilder`, after `Edge`:

```csharp
    /// <summary>Add a perimeter-attached shape node of the built-in <c>"shape"</c> type.</summary>
    public NodeGraphBuilder ShapeNode(string id, GraphShape shape, string label, float x, float y, float? width = null, float? height = null)
    {
        Control.Nodes.Add(
            new GraphNode
            {
                Id = id,
                Type = "shape",
                Shape = shape,
                Label = label,
                X = x,
                Y = y,
                Width = width,
                Height = height,
                EdgeAttachment = EdgeAttachment.Perimeter,
            }
        );
        return this;
    }
```

- [ ] **Step 4: Add the three demos**

In `NodeGraphDemos.Entries()`, after the existing entry:

```csharp
        yield return new Entry("Flowchart", IconKind.Waypoints, () => Canvas(DiagramDemos.Flowchart()));
        yield return new Entry("UML class diagram", IconKind.Waypoints, () => Canvas(DiagramDemos.UmlClasses()));
        yield return new Entry("BPMN process", IconKind.Waypoints, () => Canvas(DiagramDemos.Bpmn()));
```

with a `Canvas` helper that docks a graph to fill the page — mirror how `NodeGraphEditor.Build` hosts its graph (read that method; it returns the control tree the demo shell expects, and the helper must return the same kind). Then add `samples/Darkraise.Win32UIDemo/Demos/DiagramDemos.cs`:

```csharp
namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;

/// <summary>Three diagrams built only from the public API, one per shape family.</summary>
internal static class DiagramDemos
{
    internal static NodeGraph Flowchart() =>
        View.NodeGraph()
            .Background(GraphBackground.Dots)
            .FitOnLoad()
            .ShapeNode("start", GraphShape.Ellipse, "Start", 40f, 40f, 120f, 56f)
            .ShapeNode("input", GraphShape.Parallelogram, "Read order", 40f, 160f, 150f, 60f)
            .ShapeNode("check", GraphShape.Diamond, "In stock?", 40f, 290f, 150f, 90f)
            .ShapeNode("ship", GraphShape.RoundedRectangle, "Ship it", 300f, 305f, 130f, 60f)
            .ShapeNode("backorder", GraphShape.Document, "Backorder note", 40f, 450f, 150f, 80f)
            .ShapeNode("db", GraphShape.Cylinder, "Orders", 300f, 440f, 100f, 90f)
            .ShapeNode("end", GraphShape.Ellipse, "End", 520f, 305f, 100f, 56f)
            .ShapeNode("note", GraphShape.StickyNote, "Backorders email the customer", 520f, 440f, 180f, 90f)
            .Edge(new GraphEdge { Id = "e1", SourceId = "start", TargetId = "input", Routing = GraphEdgeRouting.Straight }.Markers(GraphMarker.None, GraphMarker.ArrowClosed))
            .Edge(new GraphEdge { Id = "e2", SourceId = "input", TargetId = "check", Routing = GraphEdgeRouting.Straight }.Markers(GraphMarker.None, GraphMarker.ArrowClosed))
            .Edge(new GraphEdge { Id = "e3", SourceId = "check", TargetId = "ship", Routing = GraphEdgeRouting.SmoothStep, Label = "yes" }.Markers(GraphMarker.None, GraphMarker.ArrowClosed))
            .Edge(new GraphEdge { Id = "e4", SourceId = "check", TargetId = "backorder", Routing = GraphEdgeRouting.SmoothStep, Label = "no" }.Markers(GraphMarker.None, GraphMarker.ArrowClosed))
            .Edge(new GraphEdge { Id = "e5", SourceId = "ship", TargetId = "db", Routing = GraphEdgeRouting.Straight }.Dash(GraphDash.Dashed).Markers(GraphMarker.None, GraphMarker.ArrowOpen))
            .Edge(new GraphEdge { Id = "e6", SourceId = "ship", TargetId = "end", Routing = GraphEdgeRouting.Straight }.Markers(GraphMarker.None, GraphMarker.ArrowClosed))
            .Edge(new GraphEdge { Id = "e7", SourceId = "backorder", TargetId = "end", Routing = GraphEdgeRouting.Step }.Waypoints(new GraphPoint(470f, 490f), new GraphPoint(470f, 333f)).Markers(GraphMarker.None, GraphMarker.ArrowClosed))
            .Build();

    internal static NodeGraph UmlClasses() =>
        View.NodeGraph()
            .Background(GraphBackground.Lines)
            .FitOnLoad()
            .Node(new GraphNode { Id = "order", Type = "shape", Label = "Order", X = 40f, Y = 40f, Width = 180f, Height = 130f }
                .Shape(GraphShape.UmlClass).Perimeter()
                .ShapeData(d => d.Compartments = new[] { new[] { "+ id: int", "+ total: Money" }, new[] { "+ Submit()", "+ Cancel()" } }))
            .Node(new GraphNode { Id = "line", Type = "shape", Label = "OrderLine", X = 340f, Y = 40f, Width = 180f, Height = 110f }
                .Shape(GraphShape.UmlClass).Perimeter()
                .ShapeData(d => d.Compartments = new[] { new[] { "+ qty: int", "+ price: Money" } }))
            .Node(new GraphNode { Id = "payable", Type = "shape", Label = "Payable", X = 40f, Y = 260f, Width = 180f, Height = 90f }
                .Shape(GraphShape.UmlInterface).Perimeter())
            .Node(new GraphNode { Id = "customer", Type = "shape", Label = "Customer", X = 340f, Y = 260f, Width = 40f, Height = 70f }
                .Shape(GraphShape.UmlActor).Perimeter())
            .Node(new GraphNode { Id = "pkg", Type = "shape", Label = "Sales", X = 560f, Y = 40f, Width = 160f, Height = 110f }
                .Shape(GraphShape.UmlPackage).Perimeter())
            .Node(new GraphNode { Id = "note", Type = "shape", Label = "Totals are recomputed on submit", X = 560f, Y = 230f, Width = 160f, Height = 80f }
                .Shape(GraphShape.UmlNote).Perimeter())
            .Edge(new GraphEdge { Id = "composes", SourceId = "order", TargetId = "line", Routing = GraphEdgeRouting.Straight, Label = "1..*" }.Markers(GraphMarker.DiamondFilled, GraphMarker.None))
            .Edge(new GraphEdge { Id = "realises", SourceId = "order", TargetId = "payable", Routing = GraphEdgeRouting.Straight }.Dash(GraphDash.Dashed).Markers(GraphMarker.None, GraphMarker.TriangleHollow))
            .Edge(new GraphEdge { Id = "places", SourceId = "customer", TargetId = "order", Routing = GraphEdgeRouting.Straight, Label = "places" }.Markers(GraphMarker.None, GraphMarker.ArrowOpen))
            .Edge(new GraphEdge { Id = "annotates", SourceId = "note", TargetId = "order", Routing = GraphEdgeRouting.Straight }.Dash(GraphDash.Dotted))
            .Build();

    internal static NodeGraph Bpmn() =>
        View.NodeGraph()
            .Background(GraphBackground.Dots)
            .FitOnLoad()
            .Node(new GraphNode { Id = "pool", Type = "shape", X = 20f, Y = 20f, Width = 760f, Height = 240f }
                .Shape(GraphShape.BpmnPool).ShapeData(d => d.Compartments = new[] { new[] { "Order desk" } }))
            .Node(new GraphNode { Id = "start", Type = "shape", Label = "Order received", X = 80f, Y = 120f, Width = 40f, Height = 40f, ParentId = "pool" }
                .Shape(GraphShape.BpmnStartEvent).Perimeter().ShapeData(d => d.EventIcon = BpmnEventIcon.Message))
            .Node(new GraphNode { Id = "review", Type = "shape", Label = "Review order", X = 180f, Y = 105f, Width = 120f, Height = 70f, ParentId = "pool" }
                .Shape(GraphShape.BpmnTask).Perimeter().ShapeData(d => d.TaskMarker = BpmnTaskMarker.User))
            .Node(new GraphNode { Id = "gate", Type = "shape", Label = "Approved?", X = 360f, Y = 115f, Width = 50f, Height = 50f, ParentId = "pool" }
                .Shape(GraphShape.BpmnExclusiveGateway).Perimeter())
            .Node(new GraphNode { Id = "fulfil", Type = "shape", Label = "Fulfil", X = 470f, Y = 60f, Width = 120f, Height = 70f, ParentId = "pool" }
                .Shape(GraphShape.BpmnSubProcess).Perimeter())
            .Node(new GraphNode { Id = "reject", Type = "shape", Label = "Notify rejection", X = 470f, Y = 160f, Width = 120f, Height = 70f, ParentId = "pool" }
                .Shape(GraphShape.BpmnTask).Perimeter().ShapeData(d => d.TaskMarker = BpmnTaskMarker.Service))
            .Node(new GraphNode { Id = "end", Type = "shape", Label = "Done", X = 680f, Y = 120f, Width = 40f, Height = 40f, ParentId = "pool" }
                .Shape(GraphShape.BpmnEndEvent).Perimeter())
            .Node(new GraphNode { Id = "store", Type = "shape", Label = "Orders DB", X = 200f, Y = 290f, Width = 50f, Height = 50f }
                .Shape(GraphShape.BpmnDataStore).Perimeter())
            .Edge(new GraphEdge { Id = "f1", SourceId = "start", TargetId = "review", Routing = GraphEdgeRouting.Straight }.Markers(GraphMarker.None, GraphMarker.ArrowClosed))
            .Edge(new GraphEdge { Id = "f2", SourceId = "review", TargetId = "gate", Routing = GraphEdgeRouting.Straight }.Markers(GraphMarker.None, GraphMarker.ArrowClosed))
            .Edge(new GraphEdge { Id = "f3", SourceId = "gate", TargetId = "fulfil", Routing = GraphEdgeRouting.SmoothStep, Label = "yes" }.Markers(GraphMarker.None, GraphMarker.ArrowClosed))
            .Edge(new GraphEdge { Id = "f4", SourceId = "gate", TargetId = "reject", Routing = GraphEdgeRouting.SmoothStep, Label = "no" }.Markers(GraphMarker.None, GraphMarker.ArrowClosed))
            .Edge(new GraphEdge { Id = "f5", SourceId = "fulfil", TargetId = "end", Routing = GraphEdgeRouting.SmoothStep }.Markers(GraphMarker.None, GraphMarker.ArrowClosed))
            .Edge(new GraphEdge { Id = "f6", SourceId = "reject", TargetId = "end", Routing = GraphEdgeRouting.SmoothStep }.Markers(GraphMarker.None, GraphMarker.ArrowClosed))
            .Edge(new GraphEdge { Id = "assoc", SourceId = "review", TargetId = "store", Routing = GraphEdgeRouting.Straight }.Dash(GraphDash.Dotted).Markers(GraphMarker.None, GraphMarker.ArrowOpen))
            .Build();
}
```

The pool is not perimeter-attached and has no edges, so it needs no grips; its lanes are omitted here because a single-lane pool reads the same. Every colour in these demos comes from the theme (no `Style` colours are set).

- [ ] **Step 5: Run the tests and build the demo**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphBuilderShapeTests"` → 2 passed.
Run: `dotnet build samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj -c Debug` → 0 errors.
Run the demo and open each of the three entries; every shape must paint, edges must meet outlines, and dragging a node must keep its edges attached. Run `dotnet build-server shutdown` afterwards.

- [ ] **Step 6: Run the full suite and record the count**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug`
Expected: passed ≥ 10,600 + the new tests, failed = 3 (the pre-existing `CalendarRangeFocusTests` only), no new warnings. Record the numbers in the commit body.

- [ ] **Step 7: Commit**

```bash
git add src/Darkraise.Win32UI/Builder/NodeGraphBuilder.cs src/Darkraise.Win32UI/Builder/GraphNodeShapeExtensions.cs samples/Darkraise.Win32UIDemo/Demos/NodeGraphDemos.cs samples/Darkraise.Win32UIDemo/Demos/DiagramDemos.cs tests/Darkraise.Tests/Win32UI/NodeGraphBuilderShapeTests.cs
git commit -m "feat(nodegraph): add shape builder helpers and demos"
```

---

## Plan self-review

**Spec coverage (Spec 3 §4–§5, §7 for 3a):** §4.1 model → Tasks 1–2; §4.2 geometry and `ShapeContent` → Tasks 3–5; §4.3 pools/lanes as plain attached shapes → Task 10; §4.4 sticky note as a node → Task 4/5; §5.1 perimeter attachment and grips → Tasks 6–7; §5.2 dash, corner radius, markers → Tasks 11–12; §5.3 waypoints, editing, reconnect keeps them → Tasks 13–14; §7 JSON v3, builder, demo → Tasks 15–16. Not in 3a by design: `zIndex`, `labelEditable`, annotation `movable`/`resizable` keys (plan 3b adds them to the v3 schema without a further bump).

**Known approximations, stated in the spec:** rounded-rectangle and task perimeters use the rectangle; the Bezier side at a perimeter end is the normal's dominant axis; the pool title band rotation assumes `Rotate` takes degrees (Task 10 verifies).

**Type consistency check:** `EndpointFor` returns `(GraphPoint Point, HandleSide Side)?` in Tasks 6, 7, 13, 14; `PerimeterGripFor(GraphNode, HandleKind)` in Tasks 6–7; `ResolvedStyle` is the nested record used by all three `ShapeContent` partials; `GraphPointCollection.Replace` is used by Task 14's escape path and Task 16's extension; `RecordingDrawingContext.Dashes` is added in Task 11 and read there only.

## Execution ledger (2026-08-25)

Executed inline on `feat/nodegraph-spec3a`, 16 tasks in 19 commits (`d396c4a5..e078f3b1`). Independent
review seats on Tasks 6-7 and Task 14 (two Fable reviewers); every substantive finding was verified
against the code and fixed with a regression test in its own commit:

- `0e87296e fix(nodegraph): harden perimeter grips and reconnects` - N/S grips shadowed the Top/Bottom
  resize grips; `CompleteReconnect` recorded synthetic handle ids; a drag from a Target handle could
  not land on a perimeter node; stale grip cache on `OnNodeReplaced`; the validation hook saw grip ids
  the commit then nulled. `Normalise` now nulls perimeter ids for every caller.
- `7b654a55 fix(nodegraph): harden waypoint editing gestures` - Win32 delivers a double-click as press
  + double-click, so the removal ran inside an armed drag; `PruneGesture`/`CancelActiveGesture` did not
  know `DraggingWaypoint`; grips under a node were unreachable; a click on a midpoint grip inserted a
  point and every release raised an event; grips showed on locked graphs and hidden endpoints;
  SmoothStep collapsed the exit offset; `Replace` with its own collection emptied it.
- `e078f3b1 fix(nodegraph): unfilled pools and wider label strips` - found by capturing the demo: a
  pool's fill hid the flows drawn across it (edges paint beneath every host); label strips under
  small shapes elided their names.

Deviations from the plan text: `NodeGraphMarkerTests.cs` already existed, so the new marker tests
live in `NodeGraphMarkerSetTests.cs`; `DashStyle` gained value equality and `Describe()`; the
ShapeGeometryRegistry default arm falls back to the rectangle once every member is mapped; the pool
title band uses the world-space pivot dance (ops post-multiply); `PressCanvas` skips the waypoint
grip check under Shift/Ctrl so selection gestures still win.

Gate at close: `dotnet test` 10,707 passed / 3 failed (the pre-existing `CalendarRangeFocusTests`) /
1 skipped, up from 10,600 at branch time; `Darkraise.Win32UI` non-incremental build 397 warnings, the
baseline. Demo pages "Flowchart", "UML class diagram" and "BPMN process" captured through
`DRUI_CAPTURE_DIR` and inspected.
