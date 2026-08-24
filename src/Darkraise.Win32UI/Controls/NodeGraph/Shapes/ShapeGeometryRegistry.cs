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
            GraphShape.BpmnStartEvent or GraphShape.BpmnIntermediateEvent or GraphShape.BpmnEndEvent => BpmnEventGeometry.Instance,
            GraphShape.BpmnExclusiveGateway or GraphShape.BpmnParallelGateway or GraphShape.BpmnInclusiveGateway or GraphShape.BpmnEventGateway => BpmnGatewayGeometry.Instance,
            GraphShape.BpmnDataObject => BpmnDataObjectGeometry.Instance,
            GraphShape.BpmnDataStore => BpmnDataStoreGeometry.Instance,
            _ => throw new NotSupportedException($"No geometry is registered for {shape}."),
        };
}
