namespace Darkraise.Win32UI.Draml;

using Darkraise.Win32UI.Controls;

/// <summary>
/// Handles a container's attached attributes on its children — <c>GridPanel.Row="1"</c> on a
/// child of a <c>&lt;GridPanel&gt;</c>. The owner prefix must equal the parent element's name;
/// all of a child's attached values are collected and applied in one call so composite
/// placement APIs (row + column + spans) receive them together.
/// </summary>
public sealed class DramlAttachedHandler(IEnumerable<string> attributes, Action<Control, Control, DramlAttachedContext> apply)
{
    internal IReadOnlySet<string> Attributes { get; } = attributes.ToHashSet(StringComparer.Ordinal);

    internal Action<Control, Control, DramlAttachedContext> Apply { get; } = apply;
}

/// <summary>
/// Typed access to a child's collected attached-attribute values. Validation failures throw
/// <see cref="FormatException"/>, converted by the loader to positioned exceptions.
/// </summary>
public sealed class DramlAttachedContext
{
    private readonly IReadOnlyDictionary<string, string> _values;

    internal DramlAttachedContext(IReadOnlyDictionary<string, string> values) => _values = values;

    public string? Attribute(string name) => _values.GetValueOrDefault(name);

    public int? IntAttribute(string name) =>
        Attribute(name) is { } value
            ? int.TryParse(value, out var i)
                ? i
                : throw new FormatException($"'{name}' expected an integer, got '{value}'")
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
}
