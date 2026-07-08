namespace Darkraise.Win32UI.Draml;

using System.Xml.Linq;
using Darkraise.Win32UI.Controls;

/// <summary>
/// Handles a named non-control child element of a draml element (a Segment inside a
/// SegmentedControl, a Tab inside a TabControl). Declares which attributes the child accepts —
/// anything else is rejected with a positioned error — and whether it may host nested control
/// content (built via <see cref="DramlChildContext.BuildContent"/>).
/// </summary>
public sealed class DramlChildHandler(
    IEnumerable<string> attributes,
    bool allowsContent,
    Action<Control, DramlChildContext> apply
)
{
    internal IReadOnlySet<string> Attributes { get; } = attributes.ToHashSet(StringComparer.Ordinal);

    internal bool AllowsContent { get; } = allowsContent;

    internal Action<Control, DramlChildContext> Apply { get; } = apply;
}

/// <summary>
/// Typed access to an item child element's attributes and nested content. Validation failures
/// throw <see cref="FormatException"/>, which the loader converts to a positioned
/// <see cref="DramlParseException"/>.
/// </summary>
public sealed class DramlChildContext
{
    private readonly XElement _element;
    private readonly Func<XElement, Control> _buildChild;

    internal DramlChildContext(XElement element, Func<XElement, Control> buildChild)
    {
        _element = element;
        _buildChild = buildChild;
    }

    public string? Attribute(string name) => _element.Attribute(name)?.Value;

    public string Require(string name) =>
        Attribute(name) ?? throw new FormatException($"<{_element.Name.LocalName}> requires a '{name}' attribute");

    public int? IntAttribute(string name) =>
        Attribute(name) is { } value
            ? int.TryParse(value, out var i)
                ? i
                : throw new FormatException($"'{name}' expected an integer, got '{value}'")
            : null;

    public bool? BoolAttribute(string name) =>
        Attribute(name) is { } value
            ? bool.TryParse(value, out var b)
                ? b
                : throw new FormatException($"'{name}' expected true/false, got '{value}'")
            : null;

    public TEnum? EnumAttribute<TEnum>(string name)
        where TEnum : struct, Enum =>
        Attribute(name) is { } value
            ? Enum.TryParse<TEnum>(value, ignoreCase: false, out var e)
                ? e
                : throw new FormatException(
                    $"'{name}' expected one of [{string.Join(", ", Enum.GetNames<TEnum>())}], got '{value}'"
                )
            : null;

    /// <summary>Builds the single nested control subtree, or null when the element is empty.</summary>
    public Control? BuildContent()
    {
        var children = _element.Elements().ToArray();
        return children.Length switch
        {
            0 => null,
            1 => _buildChild(children[0]),
            _ => throw new FormatException(
                $"<{_element.Name.LocalName}> must contain at most one control element — wrap several in a container"
            ),
        };
    }
}
