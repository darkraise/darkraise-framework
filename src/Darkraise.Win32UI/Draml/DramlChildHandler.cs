namespace Darkraise.Win32UI.Draml;

using System.Windows.Input;
using System.Xml.Linq;
using Darkraise.Win32UI.Controls;

/// <summary>
/// Handles a named non-control child element of a draml element (a Segment inside a
/// SegmentedControl, a Tab inside a TabControl). Declares which attributes the child accepts —
/// anything else is rejected with a positioned error — and whether it may host nested control
/// content (built via <see cref="DramlChildContext.BuildContent"/>) or nested item elements of
/// its own name (mapped via <see cref="DramlChildContext.Items{T}"/> — the recursion point for
/// tree-shaped item models like TreeView nodes and Menu submenus).
/// </summary>
public sealed class DramlChildHandler(
    IEnumerable<string> attributes,
    bool allowsContent,
    Action<Control, DramlChildContext> apply,
    bool allowsNestedItems = false
)
{
    internal IReadOnlySet<string> Attributes { get; } = attributes.ToHashSet(StringComparer.Ordinal);

    internal bool AllowsContent { get; } = allowsContent;

    internal Action<Control, DramlChildContext> Apply { get; } = apply;

    internal bool AllowsNestedItems { get; } =
        allowsContent && allowsNestedItems
            ? throw new ArgumentException("An item child cannot both host control content and nest items.")
            : allowsNestedItems;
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
    private readonly Func<string, ICommand> _resolveCommand;

    internal DramlChildContext(XElement element, Func<XElement, Control> buildChild, Func<string, ICommand> resolveCommand)
    {
        _element = element;
        _buildChild = buildChild;
        _resolveCommand = resolveCommand;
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

    /// <summary>
    /// Resolves a command-valued attribute (default <c>Command</c>) against the DataContext,
    /// or null when the attribute is absent.
    /// </summary>
    public ICommand? CommandAttribute(string name = "Command") =>
        Attribute(name) is { } memberName ? _resolveCommand(memberName) : null;

    /// <summary>
    /// Maps each nested item element (declared via <c>allowsNestedItems</c>; always the same
    /// element name) through <paramref name="build"/> — the recursion point for tree-shaped item
    /// models. A <see cref="FormatException"/> thrown while building a nested item is re-thrown
    /// positioned at that item's own element, so errors deep in a tree point at the right line.
    /// </summary>
    public IReadOnlyList<T> Items<T>(Func<DramlChildContext, T> build)
    {
        var results = new List<T>();
        foreach (var child in _element.Elements())
        {
            var context = new DramlChildContext(child, _buildChild, _resolveCommand);
            try
            {
                results.Add(build(context));
            }
            catch (FormatException ex)
            {
                throw DramlBuilder.Error(
                    child,
                    $"Invalid <{child.Name.LocalName}> in <{_element.Name.LocalName}>: {ex.Message}."
                );
            }
        }
        return results;
    }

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
