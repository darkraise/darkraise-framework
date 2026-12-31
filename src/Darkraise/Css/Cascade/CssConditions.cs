using Darkraise.Css.Selectors;
using Darkraise.Css.Syntax;
using Darkraise.Css.Values;

namespace Darkraise.Css.Cascade;

/// <summary>
/// A media query list (Media Queries 4: types, <c>not</c>/<c>only</c>, <c>and</c>/<c>or</c>/<c>not</c> conditions,
/// plain, prefixed and range features). A query that does not parse is <c>not all</c>; an unknown feature is false.
/// </summary>
internal sealed class MediaQueryList
{
    internal static readonly MediaQueryList All = new([], printOnly: false);

    private readonly Func<CssMedia, bool>[] _queries;

    private MediaQueryList(Func<CssMedia, bool>[] queries, bool printOnly)
    {
        _queries = queries;
        IsPrintOnly = printOnly;
    }

    // Every query names the print type, so the rules are for printing only (D4 Ignored unless the page is printed).
    internal bool IsPrintOnly { get; }

    internal bool Matches(CssMedia media)
    {
        if (_queries.Length == 0)
            return true;
        foreach (Func<CssMedia, bool> query in _queries)
            if (query(media))
                return true;
        return false;
    }

    internal static MediaQueryList Parse(IReadOnlyList<CssComponentValue> prelude)
    {
        List<List<CssComponentValue>> parts = ConditionReader.SplitCommas(prelude);
        if (parts is [[]])
            return All;
        var queries = new Func<CssMedia, bool>[parts.Count];
        bool printOnly = true;
        for (int i = 0; i < parts.Count; i++)
        {
            var reader = new ConditionReader(parts[i]);
            (Func<CssMedia, bool>? query, bool print) = ParseQuery(reader);
            queries[i] = query is not null && reader.AtEnd ? query : static _ => false;
            printOnly &= print;
        }
        return new MediaQueryList(queries, printOnly);
    }

    private static (Func<CssMedia, bool>? Query, bool Print) ParseQuery(ConditionReader reader)
    {
        int start = reader.Position;
        if (reader.Peek is CssToken { Kind: CssTokenKind.Ident })
        {
            bool negate = false;
            if (reader.TryIdent("not"))
                negate = true;
            else
                reader.TryIdent("only");
            if (
                reader.Next() is CssToken { Kind: CssTokenKind.Ident } type
                && type.Value.ToLowerInvariant() is var name
                && name is not ("not" or "only" or "and" or "or")
            )
            {
                Func<CssMedia, bool> typeMatches = name switch
                {
                    "all" => static _ => true,
                    "screen" => static m => !m.IsPrint,
                    "print" => static m => m.IsPrint,
                    _ => static _ => false,
                };
                Func<CssMedia, bool?> condition = static _ => true;
                if (reader.TryIdent("and"))
                {
                    if (ParseCondition(reader, allowOr: false) is not { } c)
                        return (null, false);
                    condition = c;
                }
                return (m => (typeMatches(m) && condition(m) == true) != negate, name == "print" && !negate);
            }
            reader.Position = start;
        }
        Func<CssMedia, bool?>? whole = ParseCondition(reader, allowOr: true);
        return (whole is null ? null : m => whole(m) == true, false);
    }

    private static Func<CssMedia, bool?>? ParseCondition(ConditionReader reader, bool allowOr) =>
        ConditionReader.ParseLogic(reader, allowOr, InParens);

    private static Func<CssMedia, bool?>? InParens(CssSimpleBlock block)
    {
        var inner = new ConditionReader(block.Contents);
        int start = inner.Position;
        if (ParseCondition(inner, allowOr: true) is { } nested && inner.AtEnd)
            return nested;
        inner.Position = start;
        return MediaFeature.Parse(inner);
    }
}

/// <summary>One media feature in parentheses, as a test of the environment; null when it does not parse.</summary>
internal static class MediaFeature
{
    internal enum Op
    {
        Equal,
        Less,
        LessOrEqual,
        Greater,
        GreaterOrEqual,
    }

    internal static Func<CssMedia, bool?>? Parse(ConditionReader reader)
    {
        if (reader.Peek is CssToken { Kind: CssTokenKind.Ident } first)
        {
            reader.Next();
            string name = first.Value.ToLowerInvariant();
            if (reader.AtEnd)
                return Boolean(name);
            if (reader.TryColon())
                return reader.ReadValueToEnd() is { } value ? Plain(name, value) : null;
            if (ReadOp(reader) is { } op && reader.ReadValueToEnd() is { } right)
                return Range(name, op, right);
            return null;
        }
        // value op name [op value]
        if (reader.ReadValueUntilOp() is not { } left || ReadOp(reader) is not { } firstOp)
            return null;
        if (reader.Next() is not CssToken { Kind: CssTokenKind.Ident } feature)
            return null;
        string featureName = feature.Value.ToLowerInvariant();
        Func<CssMedia, bool?> lower = Range(featureName, Flip(firstOp), left);
        if (reader.AtEnd)
            return lower;
        if (ReadOp(reader) is not { } secondOp || reader.ReadValueToEnd() is not { } upper)
            return null;
        bool ascending = firstOp is Op.Less or Op.LessOrEqual;
        if (ascending != secondOp is Op.Less or Op.LessOrEqual || firstOp == Op.Equal || secondOp == Op.Equal)
            return null;
        Func<CssMedia, bool?> high = Range(featureName, secondOp, upper);
        return m => lower(m) is { } a && high(m) is { } b ? a && b : null;
    }

    internal static Op Flip(Op op) =>
        op switch
        {
            Op.Less => Op.Greater,
            Op.LessOrEqual => Op.GreaterOrEqual,
            Op.Greater => Op.Less,
            Op.GreaterOrEqual => Op.LessOrEqual,
            _ => Op.Equal,
        };

    internal static Op? ReadOp(ConditionReader reader)
    {
        if (reader.Peek is not CssToken { Kind: CssTokenKind.Delim } delim)
            return null;
        reader.Next();
        bool equals = reader.PeekImmediate is CssToken { Kind: CssTokenKind.Delim, Value: "=" };
        switch (delim.Value)
        {
            case "=":
                return Op.Equal;
            case "<":
                if (equals)
                    reader.Next();
                return equals ? Op.LessOrEqual : Op.Less;
            case ">":
                if (equals)
                    reader.Next();
                return equals ? Op.GreaterOrEqual : Op.Greater;
            default:
                return null;
        }
    }

    private static Func<CssMedia, bool?>? Boolean(string name) =>
        name switch
        {
            "width" or "height" or "device-width" or "device-height" or "resolution" => m => true,
            "color" or "hover" or "any-hover" or "pointer" or "any-pointer" => m => Discrete(name, null, m),
            "monochrome" or "grid" or "inverted-colors" or "forced-colors" => m => false,
            "prefers-reduced-motion" => m => m.PrefersReducedMotion,
            "prefers-color-scheme" or "orientation" or "prefers-contrast" or "scripting" => m => true,
            _ => null,
        };

    private static Func<CssMedia, bool?>? Plain(string name, IReadOnlyList<CssComponentValue> value)
    {
        foreach ((string prefix, Op op) in (ReadOnlySpan<(string, Op)>)[("min-", Op.GreaterOrEqual), ("max-", Op.LessOrEqual)])
            if (name.StartsWith(prefix, StringComparison.Ordinal))
                return IsRange(name[prefix.Length..]) ? Range(name[prefix.Length..], op, value) : null;
        if (IsRange(name))
            return Range(name, Op.Equal, value);
        if (value is not [CssToken { Kind: CssTokenKind.Ident } keyword])
            return null;
        string word = keyword.Value.ToLowerInvariant();
        return Discrete(name, word, CssMedia.Default) is null ? null : m => Discrete(name, word, m);
    }

    private static bool IsRange(string name) =>
        name is "width" or "height" or "device-width" or "device-height" or "aspect-ratio" or "color" or "resolution";

    private static Func<CssMedia, bool?> Range(string name, Op op, IReadOnlyList<CssComponentValue> value) =>
        m =>
        {
            double? actual = name switch
            {
                "width" or "device-width" => m.ViewportWidth,
                "height" or "device-height" => m.ViewportHeight,
                "aspect-ratio" => m.ViewportWidth / m.ViewportHeight,
                "color" => 8,
                // As floats: a zoom of 1.1 on a display at 150 % is not 1.65 to the last bit.
                "resolution" => (float)m.DevicePixelRatio,
                _ => null,
            };
            double? expected = name switch
            {
                "aspect-ratio" => Ratio(value),
                "color" => value is [CssToken { Kind: CssTokenKind.Number } n] ? n.NumericValue : null,
                "resolution" => (float?)Resolution(value),
                _ => Length(value, m),
            };
            if (actual is not { } a || expected is not { } e)
                return null;
            // No density is a whole number of dots to the centimetre: two decimals of the ratio count, as in Chrome.
            if (
                value is [CssToken { Kind: CssTokenKind.Dimension } unit]
                && unit.Unit.Equals("dpcm", StringComparison.OrdinalIgnoreCase)
            )
                (a, e) = (Math.Floor(a * 100 + 0.5), Math.Floor(e * 100 + 0.5));
            return op switch
            {
                Op.Equal => a == e,
                Op.Less => a < e,
                Op.LessOrEqual => a <= e,
                Op.Greater => a > e,
                _ => a >= e,
            };
        };

    private static bool? Discrete(string name, string? value, CssMedia media)
    {
        string? actual = name switch
        {
            "orientation" => media.ViewportHeight >= media.ViewportWidth ? "portrait" : "landscape",
            "prefers-color-scheme" => media.ColorScheme == CssColorScheme.Dark ? "dark" : "light",
            "prefers-reduced-motion" => media.PrefersReducedMotion ? "reduce" : "no-preference",
            "hover" or "any-hover" => media.CanHover ? "hover" : "none",
            "pointer" or "any-pointer" => media.CanHover ? "fine" : "coarse",
            "prefers-contrast" => "no-preference",
            "forced-colors" or "inverted-colors" => "none",
            "scripting" => "enabled",
            "display-mode" => "browser",
            "color" => "8",
            _ => null,
        };
        if (actual is null)
            return null;
        if (value is null)
            return actual is not ("none" or "no-preference");
        string[] allowed = name switch
        {
            "orientation" => ["portrait", "landscape"],
            "prefers-color-scheme" => ["light", "dark"],
            "prefers-reduced-motion" or "prefers-contrast" => ["no-preference", "reduce", "more", "less", "custom"],
            "hover" or "any-hover" => ["hover", "none"],
            "pointer" or "any-pointer" => ["none", "coarse", "fine"],
            "forced-colors" => ["none", "active"],
            "inverted-colors" => ["none", "inverted"],
            "scripting" => ["none", "initial-only", "enabled"],
            "display-mode" =>
            [
                "browser",
                "fullscreen",
                "standalone",
                "minimal-ui",
                "picture-in-picture",
                "window-controls-overlay",
            ],
            _ => [],
        };
        return Array.IndexOf(allowed, value) < 0 ? null : actual == value;
    }

    private static double? Length(IReadOnlyList<CssComponentValue> value, CssMedia media)
    {
        if (value is [CssToken { Kind: CssTokenKind.Number, NumericValue: 0 }])
            return 0;
        if (
            value is not [CssToken { Kind: CssTokenKind.Dimension } dimension]
            || !CssUnits.TryParse(dimension.Unit, out CssUnit unit)
        )
            return null;
        if (CssUnits.KindOf(unit) != CssNumericKind.Length)
            return null;
        // Relative units in a media query use the initial font size (Media Queries 4 §1.3).
        var context = new CssLengthContext(16, 16, 8, 8, media.ViewportWidth, media.ViewportHeight);
        return new CssNumericLiteral(dimension.NumericValue, unit).Resolve(context, 0);
    }

    private static double? Ratio(IReadOnlyList<CssComponentValue> value) =>
        value switch
        {
            [CssToken { Kind: CssTokenKind.Number } n] => n.NumericValue,
            [
                CssToken { Kind: CssTokenKind.Number } a,
                CssToken { Kind: CssTokenKind.Delim, Value: "/" },
                CssToken { Kind: CssTokenKind.Number } b,
            ] when b.NumericValue != 0 => a.NumericValue / b.NumericValue,
            _ => null,
        };

    private static double? Resolution(IReadOnlyList<CssComponentValue> value) =>
        value is [CssToken { Kind: CssTokenKind.Dimension } d]
            ? d.Unit.ToLowerInvariant() switch
            {
                "dppx" or "x" => d.NumericValue,
                "dpi" => d.NumericValue / 96,
                "dpcm" => d.NumericValue * 2.54 / 96,
                _ => null,
            }
            : null;
}

/// <summary>An <c>@supports</c> condition, answered from the supported set: what the value grammar reads.</summary>
internal static class SupportsCondition
{
    // Null when the prelude does not parse, which drops the rule.
    internal static bool? Evaluate(IReadOnlyList<CssComponentValue> prelude)
    {
        var reader = new ConditionReader(prelude);
        Func<CssMedia, bool?>? condition = ConditionReader.ParseLogic(reader, allowOr: true, InParens);
        return condition is null || !reader.AtEnd ? null : condition(CssMedia.Default) == true;
    }

    private static Func<CssMedia, bool?>? InParens(CssSimpleBlock block)
    {
        var inner = new ConditionReader(block.Contents);
        int start = inner.Position;
        if (ConditionReader.ParseLogic(inner, allowOr: true, InParens) is { } nested && inner.AtEnd)
            return nested;
        inner.Position = start;
        if (inner.Next() is not CssToken { Kind: CssTokenKind.Ident } name || !inner.TryColon())
            return static _ => null;
        List<CssComponentValue> value = [.. inner.Rest()];
        CssParser.RemoveImportant(value);
        if (value.Count == 0)
            return _ => name.Value.Length > 2 && name.Value.StartsWith("--", StringComparison.Ordinal);
        bool supported = Declares(Lower(name.Value), value);
        return _ => supported;
    }

    // Whether a declaration of a property, its name in lower case, is read.
    internal static bool Declares(string name, IReadOnlyList<CssComponentValue> value) =>
        value.Count > 0
        && name != "--"
        && Values.CssDeclarationParser.Parse(name, value).Status
            is not (CssDeclarationStatus.Unknown or CssDeclarationStatus.Invalid);

    internal static Func<CssMedia, bool?>? Function(CssFunction function) =>
        function.Name.Equals("selector", StringComparison.OrdinalIgnoreCase)
            ? (
                SelectorParser.Parse(function.Arguments, parent: null) is { } list
                && list.All(s => s.PseudoElement != CssPseudoElement.Unsupported)
                    ? static _ => true
                    : static _ => false
            )
            : static _ => null;

    private static string Lower(string name) => name.StartsWith("--", StringComparison.Ordinal) ? name : name.ToLowerInvariant();
}

/// <summary>Reads component values with whitespace skipped, for media and supports conditions.</summary>
internal sealed class ConditionReader(IReadOnlyList<CssComponentValue> values)
{
    internal int Position { get; set; }

    internal bool AtEnd
    {
        get
        {
            SkipWhitespace();
            return Position >= values.Count;
        }
    }

    internal CssComponentValue? Peek
    {
        get
        {
            SkipWhitespace();
            return Position < values.Count ? values[Position] : null;
        }
    }

    // The next value without skipping whitespace first: '<' '=' is one operator only when nothing separates them.
    internal CssComponentValue? PeekImmediate => Position < values.Count ? values[Position] : null;

    internal CssComponentValue? Next()
    {
        SkipWhitespace();
        return Position < values.Count ? values[Position++] : null;
    }

    internal bool TryIdent(string name)
    {
        if (Peek is CssToken { Kind: CssTokenKind.Ident } token && token.Value.Equals(name, StringComparison.OrdinalIgnoreCase))
        {
            Position++;
            return true;
        }
        return false;
    }

    internal bool TryColon()
    {
        if (Peek is CssToken { Kind: CssTokenKind.Colon })
        {
            Position++;
            return true;
        }
        return false;
    }

    // The values left, without leading and trailing whitespace.
    internal IReadOnlyList<CssComponentValue> Rest()
    {
        SkipWhitespace();
        int end = values.Count;
        while (end > Position && values[end - 1] is CssToken { Kind: CssTokenKind.Whitespace })
            end--;
        var rest = new List<CssComponentValue>(end - Position);
        for (int i = Position; i < end; i++)
            rest.Add(values[i]);
        Position = values.Count;
        return rest;
    }

    internal IReadOnlyList<CssComponentValue>? ReadValueToEnd()
    {
        IReadOnlyList<CssComponentValue> rest = Rest();
        return rest.Count == 0 ? null : rest;
    }

    // A value before a comparison: tokens up to the first '<', '>' or '='.
    internal IReadOnlyList<CssComponentValue>? ReadValueUntilOp()
    {
        var value = new List<CssComponentValue>();
        while (Peek is { } next && next is not CssToken { Kind: CssTokenKind.Delim, Value: "<" or ">" or "=" })
        {
            value.Add(next);
            Position++;
        }
        return value.Count == 0 ? null : value;
    }

    private void SkipWhitespace()
    {
        while (Position < values.Count && values[Position] is CssToken { Kind: CssTokenKind.Whitespace })
            Position++;
    }

    // <condition> = not <in-parens> | <in-parens> [and <in-parens>]* | <in-parens> [or <in-parens>]*, three-valued.
    internal static Func<CssMedia, bool?>? ParseLogic(
        ConditionReader reader,
        bool allowOr,
        Func<CssSimpleBlock, Func<CssMedia, bool?>?> inParens
    )
    {
        if (reader.TryIdent("not"))
        {
            Func<CssMedia, bool?>? operand = Operand(reader, inParens);
            return operand is null ? null : m => !operand(m);
        }
        if (Operand(reader, inParens) is not { } first)
            return null;
        string? joiner = null;
        var operands = new List<Func<CssMedia, bool?>> { first };
        while (!reader.AtEnd)
        {
            string? word = reader.Peek is CssToken { Kind: CssTokenKind.Ident } t ? t.Value.ToLowerInvariant() : null;
            if (word is not ("and" or "or") || (word == "or" && !allowOr) || (joiner is not null && joiner != word))
                break;
            reader.Next();
            joiner = word;
            if (Operand(reader, inParens) is not { } next)
                return null;
            operands.Add(next);
        }
        if (operands.Count == 1)
            return first;
        bool and = joiner == "and";
        return m =>
        {
            bool? result = and;
            foreach (Func<CssMedia, bool?> operand in operands)
            {
                bool? value = operand(m);
                if (value == !and)
                    return !and;
                if (value is null)
                    result = null;
            }
            return result;
        };
    }

    private static Func<CssMedia, bool?>? Operand(
        ConditionReader reader,
        Func<CssSimpleBlock, Func<CssMedia, bool?>?> inParens
    ) =>
        reader.Next() switch
        {
            CssSimpleBlock { Opening: CssTokenKind.OpenParenthesis } block => inParens(block) ?? (static _ => null),
            CssFunction function => SupportsCondition.Function(function),
            _ => null,
        };

    internal static List<List<CssComponentValue>> SplitCommas(IReadOnlyList<CssComponentValue> values)
    {
        var parts = new List<List<CssComponentValue>> { new() };
        foreach (CssComponentValue value in values)
        {
            if (value is CssToken { Kind: CssTokenKind.Comma })
                parts.Add([]);
            else if (value is not CssToken { Kind: CssTokenKind.Whitespace } || parts[^1].Count > 0)
                parts[^1].Add(value);
        }
        foreach (List<CssComponentValue> part in parts)
            while (part.Count > 0 && part[^1] is CssToken { Kind: CssTokenKind.Whitespace })
                part.RemoveAt(part.Count - 1);
        return parts;
    }
}
