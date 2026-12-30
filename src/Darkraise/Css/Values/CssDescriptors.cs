using G = Darkraise.Css.Values.CssPropertyGrammars;

namespace Darkraise.Css.Values;

/// <summary>
/// The descriptors of <c>@font-face</c>: <c>src</c>, <c>font-family</c>, <c>font-weight</c>, <c>font-style</c>,
/// <c>font-stretch</c>, <c>font-display</c> and <c>unicode-range</c>. <c>unicode-range</c> is accepted whatever its
/// value and covers every character, since the tokenizer does not keep the text a range needs (Log, phase 6).
/// </summary>
internal static class CssDescriptors
{
    internal static CssValue? Parse(string name, IReadOnlyList<CssComponentValue> value)
    {
        if (name == "unicode-range")
            return value.Count > 0 ? CssKeyword.Auto : null;
        Func<CssValueReader, CssValue?>? grammar = name switch
        {
            "src" => r => CssGrammar.CommaList(r, Source),
            "font-family" => r => G.FontFamily(r, allowGeneric: false),
            "font-weight" => r => Range(r, G.FontWeight),
            "font-style" => G.FontStyle,
            "font-stretch" => r => Range(r, G.FontStretch),
            "font-display" => G.Keywords("auto block swap fallback optional"),
            _ => null,
        };
        if (grammar is null)
            return null;
        var reader = new CssValueReader(value);
        CssValue? result = grammar(reader);
        return result is not null && reader.AtEnd ? result : null;
    }

    // One value, or two as a range (`font-weight: 100 900`).
    private static CssValue? Range(CssValueReader reader, Func<CssValueReader, CssValue?> item)
    {
        if (item(reader) is not { } first)
            return null;
        return item(reader) is { } second ? new CssValueList([first, second], CssSeparator.Space) : first;
    }

    // <url> [format(<string> | <keyword>)]? [tech(…)]? | local(<family-name>)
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
            if (hintName is not ("format" or "tech"))
                return null;
            var arguments = new CssValueReader(hint.Arguments);
            var items = new List<CssValue>();
            do
            {
                CssValue? item =
                    (CssValue?)CssGrammar.String(arguments)
                    ?? (arguments.PeekKeyword() is { } keyword ? new CssCustomIdent(keyword) : null);
                if (item is null)
                    return null;
                if (item is CssCustomIdent)
                    arguments.Next();
                items.Add(item);
            } while (arguments.TryComma());
            if (!arguments.AtEnd)
                return null;
            reader.Next();
            parts.Add(new CssFunctionValue(hintName, items));
        }
        return parts.Count == 1 ? url : new CssValueList(parts, CssSeparator.Space);
    }
}
