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

    /// <summary>A starship in plan view, nose to the right: a hull with swept fins and a notched
    /// tail. For domains where a node IS a ship rather than a step.</summary>
    Starship,
}
