using Darkraise.Css.Syntax;
using G = Darkraise.Css.Values.CssPropertyGrammars;

namespace Darkraise.Css.Values;

/// <summary>The characters a <c>unicode-range</c> names: the first and the last of each range, as written.</summary>
internal sealed class CssUnicodeRanges(IReadOnlyList<(int Start, int End)> ranges) : CssValue
{
    internal IReadOnlyList<(int Start, int End)> Ranges { get; } = ranges;

    public override string ToString() =>
        string.Join(", ", Ranges.Select(range => CssToken.UnicodeRange(range.Start, range.End).Value));
}

/// <summary>The descriptors of <c>@font-face</c> (CSS Fonts 4 §4 and CSS Fonts 5 §2).</summary>
internal static class CssDescriptors
{
    private const int LastCodePoint = 0x10FFFF;

    /// <summary>A descriptor a script writes alone; null when its value is none.</summary>
    internal static CssValue? Parse(string name, string text)
    {
        List<CssDeclaration> declarations = CssParser.ParseDeclarationList($"{name}:{text}", CssLimits.Default, default);
        return declarations is [{ Important: false } only] && only.Name == name ? Parse(name, only.Value) : null;
    }

    internal static CssValue? Parse(string name, IReadOnlyList<CssComponentValue> value)
    {
        if (name == "src")
            return Sources(value);
        Func<CssValueReader, CssValue?>? grammar = name switch
        {
            "font-family" => r => G.FontFamily(r, allowGeneric: false),
            "font-weight" => r => Keyword(r, "auto") ?? Range(r, AbsoluteWeight),
            "font-style" => r => Keyword(r, "auto") ?? Style(r),
            "font-stretch" or "font-width" => r => Keyword(r, "auto") ?? Range(r, G.FontStretch),
            "font-display" => G.Keywords("auto block swap fallback optional"),
            "unicode-range" => Characters,
            "ascent-override" or "descent-override" or "line-gap-override" => r =>
                Keyword(r, "normal") ?? (CssValue?)Percentage(r),
            "size-adjust" => Percentage,
            "font-feature-settings" => G.FontFeatureSettings,
            "font-variation-settings" => G.FontVariationSettings,
            _ => null,
        };
        if (grammar is null)
            return null;
        var reader = new CssValueReader(value);
        CssValue? result = grammar(reader);
        return result is not null && reader.AtEnd ? result : null;
    }

    private static CssKeyword? Keyword(CssValueReader reader, string name) => CssGrammar.Keyword(reader, name);

    private static CssNumeric? Percentage(CssValueReader reader) =>
        CssGrammar.Numeric(reader, kind => kind == CssNumericKind.Percentage, nonNegative: true);

    private static CssValue? AbsoluteWeight(CssValueReader reader) =>
        reader.PeekKeyword() is "bolder" or "lighter" ? null : G.FontWeight(reader);

    // oblique takes one angle or two.
    private static CssValue? Style(CssValueReader reader)
    {
        if (G.FontStyle(reader) is not { } style)
            return null;
        if (style is not CssValueList { Items: [var oblique, var from] } || reader.AtEnd)
            return style;
        return CssGrammar.Angle(reader) is { } to ? new CssValueList([oblique, from, to], CssSeparator.Space) : null;
    }

    private static CssUnicodeRanges? Characters(CssValueReader reader)
    {
        var ranges = new List<(int, int)>();
        do
        {
            if (
                reader.AtEnd
                || reader.Next() is not CssToken { Kind: CssTokenKind.UnicodeRange, Range: var (start, end) }
                || start > end
                || end > LastCodePoint
            )
                return null;
            ranges.Add((start, end));
        } while (reader.TryComma());
        return new CssUnicodeRanges(ranges);
    }

    // One value, or two as a range (`font-weight: 100 900`).
    private static CssValue? Range(CssValueReader reader, Func<CssValueReader, CssValue?> item)
    {
        if (item(reader) is not { } first)
            return null;
        return item(reader) is { } second ? new CssValueList([first, second], CssSeparator.Space) : first;
    }

    // A source that cannot be read is left out, and the others stay (CSS Fonts 4 §4.3).
    private static CssValueList? Sources(IReadOnlyList<CssComponentValue> value)
    {
        var sources = new List<CssValue>();
        var part = new List<CssComponentValue>();
        for (int i = 0; i <= value.Count; i++)
        {
            if (i < value.Count && value[i] is not CssToken { Kind: CssTokenKind.Comma })
            {
                part.Add(value[i]);
                continue;
            }
            var reader = new CssValueReader([.. part]);
            part.Clear();
            if (Source(reader) is { } source && reader.AtEnd)
                sources.Add(source);
        }
        return sources.Count == 0 ? null : new CssValueList(sources, CssSeparator.Comma);
    }

    // <url> [format(<string> | <keyword>)]? [tech(<keyword>#)]? | local(<family-name>)
    private static CssValue? Source(CssValueReader reader)
    {
        if (reader.Peek is CssFunction { Name: var local } function && local.Equals("local", StringComparison.OrdinalIgnoreCase))
        {
            var arguments = new CssValueReader(function.Arguments);
            if (G.FontFamily(arguments, allowGeneric: false) is not { } family || !arguments.AtEnd)
                return null;
            reader.Next();
            return new CssFunctionValue("local", [family]);
        }
        if (CssGrammar.Url(reader) is not { } url)
            return null;
        var parts = new List<CssValue> { url };
        while (reader.Peek is CssFunction hint)
        {
            string hintName = CssValueReader.Lower(hint.Name);
            if (hintName is not ("format" or "tech") || hintName == "format" && parts.Count > 1 || parts.Count > 2)
                return null;
            var arguments = new CssValueReader(hint.Arguments);
            var items = new List<CssValue>();
            do
            {
                CssValue? item =
                    (hintName == "format" ? CssGrammar.String(arguments) : (CssValue?)null)
                    ?? (arguments.PeekKeyword() is { } keyword ? new CssCustomIdent(keyword) : null);
                if (item is null)
                    return null;
                if (item is CssCustomIdent)
                    arguments.Next();
                items.Add(item);
            } while (arguments.TryComma());
            if (!arguments.AtEnd || hintName == "format" && items.Count > 1)
                return null;
            reader.Next();
            parts.Add(new CssFunctionValue(hintName, items));
        }
        return parts.Count == 1 ? url : new CssValueList(parts, CssSeparator.Space);
    }
}
