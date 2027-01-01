using Darkraise.Css.Syntax;

namespace Darkraise.Css.Values;

internal enum CssDeclarationStatus : byte
{
    /// <summary>The value parsed; <see cref="CssParsedDeclaration.Values"/> holds one value per longhand.</summary>
    Valid,

    /// <summary>A known property whose value does not parse: the declaration is dropped.</summary>
    Invalid,

    /// <summary>A property outside the subset.</summary>
    Unknown,

    /// <summary>A property that is read and has no effect (D4's <c>Ignored</c>).</summary>
    Ignored,

    /// <summary>A custom property (<c>--name</c>): its value stays component values.</summary>
    Custom,

    /// <summary>The value holds <c>var()</c>: it is parsed once the cascade has substituted it.</summary>
    NeedsSubstitution,
}

internal readonly record struct CssPropertyValue(CssProperty Property, CssValue Value);

internal sealed class CssParsedDeclaration(
    CssDeclarationStatus status,
    CssProperty? property,
    IReadOnlyList<CssPropertyValue> values
)
{
    internal CssDeclarationStatus Status { get; } = status;

    /// <summary>The property or shorthand named, when it is in the subset.</summary>
    internal CssProperty? Property { get; } = property;

    internal IReadOnlyList<CssPropertyValue> Values { get; } = values;
}

/// <summary>Reads a declaration's value by its property's grammar, expanding shorthands into their longhands.</summary>
internal static class CssDeclarationParser
{
    // Sheet is the file of the sheet that holds the declaration, for its addresses; null for the document's own.
    internal static CssParsedDeclaration Parse(string name, IReadOnlyList<CssComponentValue> value, string? sheet)
    {
        CssParsedDeclaration parsed = Parse(name, value);
        if (sheet is null || !parsed.Values.Any(v => v.Value is CssUrl or CssImageSet or CssValueList))
            return parsed;
        return new CssParsedDeclaration(
            parsed.Status,
            parsed.Property,
            [.. parsed.Values.Select(v => v with { Value = CssUrl.From(sheet, v.Value) })]
        );
    }

    /// <param name="name">The property name, lowercased as the style sheet parser gives it.</param>
    /// <param name="value">The value without <c>!important</c>.</param>
    internal static CssParsedDeclaration Parse(string name, IReadOnlyList<CssComponentValue> value)
    {
        if (name.StartsWith("--", StringComparison.Ordinal))
            return new CssParsedDeclaration(CssDeclarationStatus.Custom, null, []);
        if (CssProperties.IsIgnored(name))
            return new CssParsedDeclaration(CssDeclarationStatus.Ignored, null, []);
        if (CssProperties.Find(name) is not { } property)
            return new CssParsedDeclaration(CssDeclarationStatus.Unknown, null, []);
        if (ContainsVar(value))
            return new CssParsedDeclaration(CssDeclarationStatus.NeedsSubstitution, property, []);

        var reader = new CssValueReader(value);
        if (CssWideKeyword(reader) is { } wide)
            return Valid(property, [.. property.Longhands.Select(l => new CssPropertyValue(l, wide))]);

        if (!property.IsShorthand)
        {
            return ParseLonghand(property, value) is { } single
                ? Valid(property, [new CssPropertyValue(property, single)])
                : Invalid(property);
        }

        CssValue?[]? expanded = property.Expand!(reader);
        if (expanded is null || !reader.AtEnd)
            return Invalid(property);
        var values = new CssPropertyValue[property.Longhands.Count];
        for (int i = 0; i < values.Length; i++)
        {
            CssProperty longhand = property.Longhands[i];
            values[i] = new CssPropertyValue(longhand, expanded[i] ?? longhand.Initial);
        }
        return Valid(property, values);
    }

    internal static CssValue? ParseLonghand(CssProperty property, IReadOnlyList<CssComponentValue> value)
    {
        var reader = new CssValueReader(value);
        CssValue? result = property.Grammar!(reader);
        return result is not null && reader.AtEnd ? result : null;
    }

    internal static List<CssComponentValue> Components(string text) =>
        CssParser.ParseComponentValues(text, CssLimits.Default, CancellationToken.None);

    // Whether the value names something substituted later: a custom property or an environment variable.
    internal static bool ContainsVar(IReadOnlyList<CssComponentValue> values)
    {
        foreach (CssComponentValue value in values)
        {
            switch (value)
            {
                case CssFunction function
                    when function.Name.Equals("var", StringComparison.OrdinalIgnoreCase)
                        || function.Name.Equals("env", StringComparison.OrdinalIgnoreCase):
                    return true;
                case CssFunction function when ContainsVar(function.Arguments):
                    return true;
                case CssSimpleBlock block when ContainsVar(block.Contents):
                    return true;
            }
        }
        return false;
    }

    private static CssKeyword? CssWideKeyword(CssValueReader reader)
    {
        string? name = reader.PeekKeyword();
        if (name is not ("inherit" or "initial" or "unset" or "revert" or "revert-layer"))
            return null;
        int start = reader.Position;
        reader.Next();
        if (reader.AtEnd)
            return CssKeyword.Of(name);
        reader.Position = start;
        return null;
    }

    private static CssParsedDeclaration Valid(CssProperty property, IReadOnlyList<CssPropertyValue> values) =>
        new(CssDeclarationStatus.Valid, property, values);

    private static CssParsedDeclaration Invalid(CssProperty property) => new(CssDeclarationStatus.Invalid, property, []);
}
