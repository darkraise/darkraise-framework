namespace Darkraise.Imaging.Metadata;

/// <summary>
/// One XMP value: a simple value, a structure or an array, with its qualifiers. A top-level property, a structure field
/// and a qualifier carry their namespace and name; an array item and a value made by a factory carry empty ones. The
/// model is immutable.
/// </summary>
public sealed class XmpProperty
{
    internal XmpProperty(
        string ns,
        string name,
        XmpPropertyKind kind,
        string? value,
        bool isUri,
        string? language,
        IReadOnlyList<XmpProperty> items,
        IReadOnlyList<XmpProperty> fields,
        IReadOnlyList<XmpProperty> qualifiers
    )
    {
        Namespace = ns;
        Name = name;
        Kind = kind;
        Value = value;
        IsUri = isUri;
        Language = language;
        Items = ReadOnlyViews.Of(items);
        Fields = ReadOnlyViews.Of(fields);
        Qualifiers = ReadOnlyViews.Of(qualifiers);
    }

    /// <summary>The namespace URI of the property, field or qualifier; empty for an array item.</summary>
    public string Namespace { get; }

    /// <summary>The local name of the property, field or qualifier; empty for an array item.</summary>
    public string Name { get; }

    /// <summary>The shape of the value.</summary>
    public XmpPropertyKind Kind { get; }

    /// <summary>The text of a simple value; <see langword="null"/> for a structure or an array.</summary>
    public string? Value { get; }

    /// <summary>Whether a simple value is a URI, stored as <c>rdf:resource</c>.</summary>
    public bool IsUri { get; }

    /// <summary>The <c>xml:lang</c> qualifier, or <see langword="null"/>.</summary>
    public string? Language { get; }

    /// <summary>The items of an array, in order; empty otherwise.</summary>
    public IReadOnlyList<XmpProperty> Items { get; }

    /// <summary>The fields of a structure, in order; empty otherwise.</summary>
    public IReadOnlyList<XmpProperty> Fields { get; }

    /// <summary>The qualifiers other than <c>xml:lang</c>, in order.</summary>
    public IReadOnlyList<XmpProperty> Qualifiers { get; }

    /// <summary>Creates a simple text value.</summary>
    /// <param name="value">The text.</param>
    /// <returns>The value.</returns>
    public static XmpProperty Simple(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new XmpProperty("", "", XmpPropertyKind.Simple, value, false, null, [], [], []);
    }

    /// <summary>Creates a simple value that is a URI, written as <c>rdf:resource</c>.</summary>
    /// <param name="value">The URI.</param>
    /// <returns>The value.</returns>
    public static XmpProperty Uri(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new XmpProperty("", "", XmpPropertyKind.Simple, value, true, null, [], [], []);
    }

    /// <summary>Creates an array of the given kind.</summary>
    /// <param name="kind"><see cref="XmpPropertyKind.Bag"/>, <see cref="XmpPropertyKind.Seq"/> or <see cref="XmpPropertyKind.Alt"/>.</param>
    /// <param name="items">The items, in order; their names are dropped.</param>
    /// <returns>The array.</returns>
    /// <exception cref="ArgumentException"><paramref name="kind"/> is not an array kind.</exception>
    public static XmpProperty Array(XmpPropertyKind kind, IReadOnlyList<XmpProperty> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (kind is not (XmpPropertyKind.Bag or XmpPropertyKind.Seq or XmpPropertyKind.Alt))
        {
            throw new ArgumentException($"{kind} is not an array kind.", nameof(kind));
        }

        return new XmpProperty("", "", kind, null, false, null, [.. items.Select(i => i.Named("", ""))], [], []);
    }

    /// <summary>Creates a language alternative holding one <c>x-default</c> value.</summary>
    /// <param name="defaultValue">The default-language text.</param>
    /// <returns>The language alternative.</returns>
    public static XmpProperty LangAlt(string defaultValue)
    {
        ArgumentNullException.ThrowIfNull(defaultValue);
        var item = new XmpProperty("", "", XmpPropertyKind.Simple, defaultValue, false, "x-default", [], [], []);
        return new XmpProperty("", "", XmpPropertyKind.Alt, null, false, null, [item], [], []);
    }

    internal static XmpProperty Struct(string ns, string name, IReadOnlyList<XmpProperty> fields) =>
        new(ns, name, XmpPropertyKind.Struct, null, false, null, [], fields, []);

    internal XmpProperty Named(string ns, string name) =>
        ns == Namespace && name == Name ? this : new(ns, name, Kind, Value, IsUri, Language, Items, Fields, Qualifiers);

    internal XmpProperty WithFields(IReadOnlyList<XmpProperty> fields) =>
        new(Namespace, Name, XmpPropertyKind.Struct, null, false, Language, [], fields, Qualifiers);

    internal XmpProperty? Field(string ns, string name)
    {
        foreach (var field in Fields)
        {
            if (field.Namespace == ns && field.Name == name)
            {
                return field;
            }
        }

        return null;
    }
}
