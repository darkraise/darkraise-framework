namespace Darkraise.Css;

/// <summary>A declaration such as <c>color: red !important</c>.</summary>
public sealed class CssDeclaration
{
    internal CssDeclaration(string name, IReadOnlyList<CssComponentValue> value, bool important, CssSourcePosition position)
    {
        Name = name;
        Value = value;
        Important = important;
        Position = position;
    }

    /// <summary>
    /// Gets the property name: ASCII-lowercased, except a custom property (<c>--name</c>), whose case is kept.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the value's component values, without the leading and trailing whitespace and the <c>!important</c> flag.
    /// </summary>
    public IReadOnlyList<CssComponentValue> Value { get; }

    /// <summary>Gets whether the declaration ended with <c>!important</c>.</summary>
    public bool Important { get; }

    internal CssSourcePosition Position { get; }
}
