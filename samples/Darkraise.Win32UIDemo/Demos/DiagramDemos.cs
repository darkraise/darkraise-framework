namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;

/// <summary>Three diagrams built only from the public API, one per shape family. Every colour comes from the theme.</summary>
internal static class DiagramDemos
{
    internal static NodeGraph Flowchart() =>
        View.NodeGraph(GraphOptions.DrawIo())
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
            .Edge(
                new GraphEdge
                {
                    Id = "e1",
                    SourceId = "start",
                    TargetId = "input",
                    Routing = GraphEdgeRouting.Straight,
                }.Markers(GraphMarker.None, GraphMarker.ArrowClosed)
            )
            .Edge(
                new GraphEdge
                {
                    Id = "e2",
                    SourceId = "input",
                    TargetId = "check",
                    Routing = GraphEdgeRouting.Straight,
                }.Markers(GraphMarker.None, GraphMarker.ArrowClosed)
            )
            .Edge(
                new GraphEdge
                {
                    Id = "e3",
                    SourceId = "check",
                    TargetId = "ship",
                    Routing = GraphEdgeRouting.SmoothStep,
                    Label = "yes",
                }.Markers(GraphMarker.None, GraphMarker.ArrowClosed)
            )
            .Edge(
                new GraphEdge
                {
                    Id = "e4",
                    SourceId = "check",
                    TargetId = "backorder",
                    Routing = GraphEdgeRouting.SmoothStep,
                    Label = "no",
                }.Markers(GraphMarker.None, GraphMarker.ArrowClosed)
            )
            .Edge(
                new GraphEdge
                {
                    Id = "e5",
                    SourceId = "ship",
                    TargetId = "db",
                    Routing = GraphEdgeRouting.Straight,
                }
                    .Dash(GraphDash.Dashed)
                    .Markers(GraphMarker.None, GraphMarker.ArrowOpen)
            )
            .Edge(
                new GraphEdge
                {
                    Id = "e6",
                    SourceId = "ship",
                    TargetId = "end",
                    Routing = GraphEdgeRouting.Straight,
                }.Markers(GraphMarker.None, GraphMarker.ArrowClosed)
            )
            .Edge(
                new GraphEdge
                {
                    Id = "e7",
                    SourceId = "backorder",
                    TargetId = "end",
                    Routing = GraphEdgeRouting.Step,
                }
                    .Waypoints(new GraphPoint(470f, 490f), new GraphPoint(470f, 333f))
                    .Markers(GraphMarker.None, GraphMarker.ArrowClosed)
            )
            .Build();

    internal static NodeGraph UmlClasses() =>
        View.NodeGraph(GraphOptions.Uml())
            .Background(GraphBackground.Lines)
            .FitOnLoad()
            .Node(
                new GraphNode
                {
                    Id = "order",
                    Type = "shape",
                    Label = "Order",
                    X = 40f,
                    Y = 40f,
                    Width = 180f,
                    Height = 130f,
                }
                    .Shape(GraphShape.UmlClass)
                    .Perimeter()
                    .ShapeData(d =>
                        d.Compartments = new[] { new[] { "+ id: int", "+ total: Money" }, new[] { "+ Submit()", "+ Cancel()" } }
                    )
            )
            .Node(
                new GraphNode
                {
                    Id = "line",
                    Type = "shape",
                    Label = "OrderLine",
                    X = 340f,
                    Y = 40f,
                    Width = 180f,
                    Height = 110f,
                }
                    .Shape(GraphShape.UmlClass)
                    .Perimeter()
                    .ShapeData(d => d.Compartments = new[] { new[] { "+ qty: int", "+ price: Money" } })
            )
            .Node(
                new GraphNode
                {
                    Id = "payable",
                    Type = "shape",
                    Label = "Payable",
                    X = 40f,
                    Y = 260f,
                    Width = 180f,
                    Height = 90f,
                }
                    .Shape(GraphShape.UmlInterface)
                    .Perimeter()
            )
            .Node(
                new GraphNode
                {
                    Id = "customer",
                    Type = "shape",
                    Label = "Customer",
                    X = 340f,
                    Y = 260f,
                    Width = 40f,
                    Height = 70f,
                }
                    .Shape(GraphShape.UmlActor)
                    .Perimeter()
            )
            .Node(
                new GraphNode
                {
                    Id = "pkg",
                    Type = "shape",
                    Label = "Sales",
                    X = 560f,
                    Y = 40f,
                    Width = 160f,
                    Height = 110f,
                }
                    .Shape(GraphShape.UmlPackage)
                    .Perimeter()
            )
            .Node(
                new GraphNode
                {
                    Id = "note",
                    Type = "shape",
                    Label = "Totals are recomputed on submit",
                    X = 560f,
                    Y = 230f,
                    Width = 160f,
                    Height = 80f,
                }
                    .Shape(GraphShape.UmlNote)
                    .Perimeter()
            )
            .Edge(
                new GraphEdge
                {
                    Id = "composes",
                    SourceId = "order",
                    TargetId = "line",
                    Routing = GraphEdgeRouting.Straight,
                    Label = "1..*",
                }.Markers(GraphMarker.DiamondFilled, GraphMarker.None)
            )
            .Edge(
                new GraphEdge
                {
                    Id = "realises",
                    SourceId = "order",
                    TargetId = "payable",
                    Routing = GraphEdgeRouting.Straight,
                }
                    .Dash(GraphDash.Dashed)
                    .Markers(GraphMarker.None, GraphMarker.TriangleHollow)
            )
            .Edge(
                new GraphEdge
                {
                    Id = "places",
                    SourceId = "customer",
                    TargetId = "order",
                    Routing = GraphEdgeRouting.Straight,
                    Label = "places",
                }.Markers(GraphMarker.None, GraphMarker.ArrowOpen)
            )
            .Edge(
                new GraphEdge
                {
                    Id = "annotates",
                    SourceId = "note",
                    TargetId = "order",
                    Routing = GraphEdgeRouting.Straight,
                }.Dash(GraphDash.Dotted)
            )
            .Build();

    internal static NodeGraph Bpmn() =>
        View.NodeGraph()
            .Background(GraphBackground.Dots)
            .FitOnLoad()
            .Node(
                new GraphNode
                {
                    Id = "pool",
                    Type = "shape",
                    X = 20f,
                    Y = 20f,
                    Width = 760f,
                    Height = 240f,
                }
                    .Shape(GraphShape.BpmnPool)
                    .ShapeData(d => d.Compartments = new[] { new[] { "Order desk" } })
            )
            .Node(
                new GraphNode
                {
                    Id = "start",
                    Type = "shape",
                    Label = "Order received",
                    X = 80f,
                    Y = 120f,
                    Width = 40f,
                    Height = 40f,
                    ParentId = "pool",
                }
                    .Shape(GraphShape.BpmnStartEvent)
                    .Perimeter()
                    .ShapeData(d => d.EventIcon = BpmnEventIcon.Message)
            )
            .Node(
                new GraphNode
                {
                    Id = "review",
                    Type = "shape",
                    Label = "Review order",
                    X = 180f,
                    Y = 105f,
                    Width = 120f,
                    Height = 70f,
                    ParentId = "pool",
                }
                    .Shape(GraphShape.BpmnTask)
                    .Perimeter()
                    .ShapeData(d => d.TaskMarker = BpmnTaskMarker.User)
            )
            .Node(
                new GraphNode
                {
                    Id = "gate",
                    Type = "shape",
                    Label = "Approved?",
                    X = 360f,
                    Y = 115f,
                    Width = 50f,
                    Height = 50f,
                    ParentId = "pool",
                }
                    .Shape(GraphShape.BpmnExclusiveGateway)
                    .Perimeter()
            )
            .Node(
                new GraphNode
                {
                    Id = "fulfil",
                    Type = "shape",
                    Label = "Fulfil",
                    X = 470f,
                    Y = 60f,
                    Width = 120f,
                    Height = 70f,
                    ParentId = "pool",
                }
                    .Shape(GraphShape.BpmnSubProcess)
                    .Perimeter()
            )
            .Node(
                new GraphNode
                {
                    Id = "reject",
                    Type = "shape",
                    Label = "Notify rejection",
                    X = 470f,
                    Y = 160f,
                    Width = 120f,
                    Height = 70f,
                    ParentId = "pool",
                }
                    .Shape(GraphShape.BpmnTask)
                    .Perimeter()
                    .ShapeData(d => d.TaskMarker = BpmnTaskMarker.Service)
            )
            .Node(
                new GraphNode
                {
                    Id = "end",
                    Type = "shape",
                    Label = "Done",
                    X = 680f,
                    Y = 120f,
                    Width = 40f,
                    Height = 40f,
                    ParentId = "pool",
                }
                    .Shape(GraphShape.BpmnEndEvent)
                    .Perimeter()
            )
            .Node(
                new GraphNode
                {
                    Id = "store",
                    Type = "shape",
                    Label = "Orders DB",
                    X = 200f,
                    Y = 290f,
                    Width = 50f,
                    Height = 50f,
                }
                    .Shape(GraphShape.BpmnDataStore)
                    .Perimeter()
            )
            .Edge(
                new GraphEdge
                {
                    Id = "f1",
                    SourceId = "start",
                    TargetId = "review",
                    Routing = GraphEdgeRouting.Straight,
                }.Markers(GraphMarker.None, GraphMarker.ArrowClosed)
            )
            .Edge(
                new GraphEdge
                {
                    Id = "f2",
                    SourceId = "review",
                    TargetId = "gate",
                    Routing = GraphEdgeRouting.Straight,
                }.Markers(GraphMarker.None, GraphMarker.ArrowClosed)
            )
            .Edge(
                new GraphEdge
                {
                    Id = "f3",
                    SourceId = "gate",
                    TargetId = "fulfil",
                    Routing = GraphEdgeRouting.SmoothStep,
                    Label = "yes",
                }.Markers(GraphMarker.None, GraphMarker.ArrowClosed)
            )
            .Edge(
                new GraphEdge
                {
                    Id = "f4",
                    SourceId = "gate",
                    TargetId = "reject",
                    Routing = GraphEdgeRouting.SmoothStep,
                    Label = "no",
                }.Markers(GraphMarker.None, GraphMarker.ArrowClosed)
            )
            .Edge(
                new GraphEdge
                {
                    Id = "f5",
                    SourceId = "fulfil",
                    TargetId = "end",
                    Routing = GraphEdgeRouting.SmoothStep,
                }.Markers(GraphMarker.None, GraphMarker.ArrowClosed)
            )
            .Edge(
                new GraphEdge
                {
                    Id = "f6",
                    SourceId = "reject",
                    TargetId = "end",
                    Routing = GraphEdgeRouting.SmoothStep,
                }.Markers(GraphMarker.None, GraphMarker.ArrowClosed)
            )
            .Edge(
                new GraphEdge
                {
                    Id = "assoc",
                    SourceId = "review",
                    TargetId = "store",
                    Routing = GraphEdgeRouting.Straight,
                }
                    .Dash(GraphDash.Dotted)
                    .Markers(GraphMarker.None, GraphMarker.ArrowOpen)
            )
            .Build();
}
