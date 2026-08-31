namespace Darkraise.Win32UI.Controls;

/// <summary>Maps every <see cref="GraphShape"/> to its stateless geometry. Every member is mapped;
/// a future member falls back to the rectangle rather than crashing a canvas.</summary>
public static class ShapeGeometryRegistry
{
    public static IShapeGeometry For(GraphShape shape) =>
        shape switch
        {
            GraphShape.Rectangle => RectangleGeometry.Instance,
            GraphShape.RoundedRectangle => RoundedRectangleGeometry.Instance,
            GraphShape.Ellipse => EllipseGeometry.Instance,
            GraphShape.Diamond => DiamondGeometry.Instance,
            GraphShape.Parallelogram => ParallelogramGeometry.Instance,
            GraphShape.Hexagon => HexagonGeometry.Instance,
            GraphShape.Triangle => TriangleGeometry.Instance,
            GraphShape.Cylinder => CylinderGeometry.Instance,
            GraphShape.Document => DocumentGeometry.Instance,
            GraphShape.Cloud => CloudGeometry.Instance,
            GraphShape.Text => TextGeometry.Instance,
            GraphShape.StickyNote => StickyNoteGeometry.Instance,
            GraphShape.UmlClass => UmlClassGeometry.Instance,
            GraphShape.UmlInterface => UmlInterfaceGeometry.Instance,
            GraphShape.UmlPackage => UmlPackageGeometry.Instance,
            GraphShape.UmlComponent => UmlComponentGeometry.Instance,
            GraphShape.UmlActor => UmlActorGeometry.Instance,
            GraphShape.UmlUseCase => UmlUseCaseGeometry.Instance,
            GraphShape.UmlNote => UmlNoteGeometry.Instance,
            GraphShape.BpmnStartEvent or GraphShape.BpmnIntermediateEvent or GraphShape.BpmnEndEvent =>
                BpmnEventGeometry.Instance,
            GraphShape.BpmnExclusiveGateway
            or GraphShape.BpmnParallelGateway
            or GraphShape.BpmnInclusiveGateway
            or GraphShape.BpmnEventGateway => BpmnGatewayGeometry.Instance,
            GraphShape.BpmnDataObject => BpmnDataObjectGeometry.Instance,
            GraphShape.BpmnDataStore => BpmnDataStoreGeometry.Instance,
            GraphShape.BpmnTask => BpmnTaskGeometry.Instance,
            GraphShape.BpmnSubProcess => BpmnSubProcessGeometry.Instance,
            GraphShape.BpmnPool => BpmnPoolGeometry.Instance,
            GraphShape.BpmnLane => BpmnLaneGeometry.Instance,
            GraphShape.Starship => StarshipGeometry.Instance,
            _ => RectangleGeometry.Instance,
        };
}
