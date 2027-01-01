using Darkraise.Css.Selectors;
using Darkraise.Css.Syntax;
using Darkraise.Css.Values;

namespace Darkraise.Css.Cascade;

/// <summary>
/// A custom property an <c>@property</c> rule registers (CSS Properties and Values 1): its syntax, whether it inherits, and its
/// initial value, null for one that has none. Its values are only checked by the syntax and stay as they are written: an
/// <c>em</c> in one is that of the element that uses it.
/// </summary>
internal sealed class RegisteredProperty
{
    private enum Repeat : byte
    {
        Once,
        Spaces,
        Commas,
    }

    // A keyword is one without a type.
    private readonly record struct Component(string Name, bool IsType, Repeat Repeat);

    private static readonly HashSet<string> Types =
    [
        "length",
        "number",
        "percentage",
        "length-percentage",
        "color",
        "image",
        "url",
        "integer",
        "angle",
        "time",
        "resolution",
        "transform-function",
        "transform-list",
        "custom-ident",
        "string",
    ];

    // Null for *, any value at all.
    private readonly Component[]? _syntax;

    private RegisteredProperty(string name, Component[]? syntax, bool inherits, CustomValue? initial)
    {
        Name = name;
        _syntax = syntax;
        Inherits = inherits;
        Initial = initial;
    }

    internal string Name { get; }

    internal bool Inherits { get; }

    internal CustomValue? Initial { get; }

    // Null for a rule that registers nothing: without a syntax or inherits, or an initial value the syntax needs and has not.
    internal static RegisteredProperty? Read(CssAtRule rule)
    {
        var prelude = new CssValueReader(rule.Prelude);
        if (
            prelude.Peek is not CssToken { Kind: CssTokenKind.Ident } name
            || !name.Value.StartsWith("--", StringComparison.Ordinal)
            || name.Value.Length == 2
        )
            return null;
        prelude.Next();
        if (!prelude.AtEnd)
            return null;
        string? syntax = null;
        bool? inherits = null;
        CustomValue? initial = null;
        foreach (CssDeclaration declaration in rule.Declarations)
        {
            var reader = new CssValueReader(declaration.Value);
            switch (declaration.Name)
            {
                case "syntax" when reader.Peek is CssToken { Kind: CssTokenKind.String } text:
                    syntax = text.Value;
                    break;
                case "inherits" when reader.PeekKeyword() is ("true" or "false") and var word:
                    inherits = word == "true";
                    break;
                case "initial-value":
                    initial = VarResolver.ValueOf(declaration.Value);
                    break;
            }
        }
        if (syntax is null || inherits is null)
            return null;
        if (syntax.Trim() == "*")
            return new RegisteredProperty(name.Value, null, inherits.Value, initial);
        if (ReadSyntax(syntax) is not { } components || initial is null)
            return null;
        var property = new RegisteredProperty(name.Value, components, inherits.Value, initial);
        return property.Read(initial, meter: null) is { } read && !DependsOnElement(read.Values)
            ? new RegisteredProperty(name.Value, components, inherits.Value, read)
            : null;
    }

    private static Component[]? ReadSyntax(string syntax)
    {
        string[] parts = syntax.Split('|');
        var components = new Component[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            string part = parts[i].Trim();
            Repeat repeat =
                part.EndsWith('+') ? Repeat.Spaces
                : part.EndsWith('#') ? Repeat.Commas
                : Repeat.Once;
            if (repeat != Repeat.Once)
                part = part[..^1];
            if (part is ['<', .. var type, '>'])
            {
                if (!Types.Contains(type) || type == "transform-list" && repeat != Repeat.Once)
                    return null;
                components[i] = new Component(type, true, repeat);
            }
            else if (CssDeclarationParser.Components(part) is [CssToken { Kind: CssTokenKind.Ident } word])
                components[i] = new Component(word.Value, false, repeat);
            else
                return null;
        }
        return components;
    }

    // A value as the syntax takes it, or null for one that it refuses. A zero without a unit becomes a length, so that it
    // is one inside a calc() too.
    internal CustomValue? Read(CustomValue value, ISelectorMeter? meter)
    {
        if (_syntax is null)
            return value;
        foreach (Component component in _syntax)
        {
            meter?.Step(1 + value.Values.Count / 4);
            if (!Fits(component, value.Values))
                continue;
            int zeros = component is { IsType: true, Name: "length" or "length-percentage" } ? value.Values.Count(IsBareZero) : 0;
            return zeros == 0
                ? value
                : new CustomValue(
                    [.. value.Values.Select(part => IsBareZero(part) ? ZeroLength : part)],
                    value.Length + 2 * zeros,
                    value.Depth,
                    value.Nesting
                );
        }
        return null;
    }

    private static readonly CssComponentValue ZeroLength = CssDeclarationParser.Components("0px")[0];

    private static bool IsBareZero(CssComponentValue value) => value is CssToken { Kind: CssTokenKind.Number, NumericValue: 0 };

    private static bool Fits(Component component, IReadOnlyList<CssComponentValue> values)
    {
        var reader = new CssValueReader(values);
        if (component.Name == "transform-list" && component.IsType)
            return IsValueOf("transform", values);
        do
        {
            if (reader.AtEnd || !FitsOne(component, reader))
                return false;
            if (component.Repeat == Repeat.Commas && !reader.AtEnd && (!reader.TryComma() || reader.AtEnd))
                return false;
        } while (component.Repeat != Repeat.Once && !reader.AtEnd);
        return reader.AtEnd;
    }

    private static bool FitsOne(Component component, CssValueReader reader)
    {
        if (!component.IsType)
        {
            if (reader.Peek is not CssToken { Kind: CssTokenKind.Ident } word || word.Value != component.Name)
                return false;
            reader.Next();
            return true;
        }
        switch (component.Name)
        {
            case "length":
                return CssGrammar.Length(reader) is not null;
            case "number":
                return CssGrammar.Number(reader) is not null;
            case "percentage":
                return CssGrammar.Numeric(reader, kind => kind == CssNumericKind.Percentage) is not null;
            case "length-percentage":
                return CssGrammar.LengthPercentage(reader) is not null;
            case "color":
                return CssGrammar.Color(reader) is not null;
            case "integer":
                return CssGrammar.Integer(reader) is not null;
            case "angle":
                return CssGrammar.Angle(reader) is not null;
            case "time":
                return CssGrammar.Time(reader) is not null;
            case "string":
                if (reader.Peek is not CssToken { Kind: CssTokenKind.String })
                    return false;
                break;
            case "custom-ident":
                if (
                    reader.PeekKeyword() is not { } keyword
                    || keyword is "initial" or "inherit" or "unset" or "revert" or "revert-layer" or "default"
                )
                    return false;
                break;
            case "resolution":
                if (
                    reader.Peek is not CssToken { Kind: CssTokenKind.Dimension } dimension
                    || dimension.Unit.ToLowerInvariant() is not ("dpi" or "dpcm" or "dppx" or "x")
                )
                    return false;
                break;
            case "url":
                if (reader.Peek is not { } address || !IsUrl(address))
                    return false;
                break;
            case "image":
                if (reader.Peek is not { } image || !IsValueOf("background-image", [image]))
                    return false;
                break;
            default:
                if (reader.Peek is not CssFunction transform || !IsValueOf("transform", [transform]))
                    return false;
                break;
        }
        reader.Next();
        return true;
    }

    private static bool IsUrl(CssComponentValue value) =>
        value is CssToken { Kind: CssTokenKind.Url }
        || value is CssFunction function && function.Name.Equals("url", StringComparison.OrdinalIgnoreCase);

    private static bool IsValueOf(string property, IReadOnlyList<CssComponentValue> values) =>
        CssDeclarationParser.Parse(property, values)
            is {
                Status: CssDeclarationStatus.Valid,
                Values: [{ Value: not CssKeyword { Name: "none" } and not CssKeyword { IsCssWide: true } }]
            };

    // An initial value is the same for every element: no length of a font or a container. The nesting of a parsed value is
    // bounded by CssLimits.MaxNesting.
    private static bool DependsOnElement(IReadOnlyList<CssComponentValue> values)
    {
        foreach (CssComponentValue value in values)
            if (
                value switch
                {
                    CssToken { Kind: CssTokenKind.Dimension } dimension => CssUnits.TryParse(dimension.Unit, out CssUnit unit)
                        && unit
                            is CssUnit.Em
                                or CssUnit.Rem
                                or CssUnit.Ex
                                or CssUnit.Ch
                                or CssUnit.Lh
                                or CssUnit.Rlh
                                or CssUnit.Cqw
                                or CssUnit.Cqh
                                or CssUnit.Cqmin
                                or CssUnit.Cqmax,
                    CssFunction function => DependsOnElement(function.Arguments),
                    CssSimpleBlock block => DependsOnElement(block.Contents),
                    _ => false,
                }
            )
                return true;
        return false;
    }
}

/// <summary>The registered custom properties of a document's sheets, and what the root element starts from.</summary>
internal sealed class RegisteredProperties
{
    internal static readonly RegisteredProperties None = new([]);

    private readonly Dictionary<string, RegisteredProperty> _properties;

    internal RegisteredProperties(Dictionary<string, RegisteredProperty> properties)
    {
        _properties = properties;
        Initial = properties
            .Values.Where(property => property.Initial is not null)
            .ToDictionary(property => property.Name, property => property.Initial!, StringComparer.Ordinal);
        NotInherited = [.. properties.Values.Where(property => !property.Inherits)];
    }

    internal IReadOnlyDictionary<string, CustomValue> Initial { get; }

    internal IReadOnlyList<RegisteredProperty> NotInherited { get; }

    // Whether every element has the same of both.
    internal bool Same(RegisteredProperties other) =>
        _properties.Count == other._properties.Count
        && _properties.All(property => ReferenceEquals(other._properties.GetValueOrDefault(property.Key), property.Value));

    internal RegisteredProperty? Find(string name) => _properties.Count == 0 ? null : _properties.GetValueOrDefault(name);
}
