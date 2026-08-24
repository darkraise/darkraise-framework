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
