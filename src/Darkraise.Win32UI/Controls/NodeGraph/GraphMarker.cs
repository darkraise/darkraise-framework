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
