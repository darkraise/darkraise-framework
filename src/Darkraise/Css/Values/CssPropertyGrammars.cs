using Darkraise.Css.Cascade;

namespace Darkraise.Css.Values;

/// <summary>
/// The grammar of each longhand of D3's subset. A grammar reads a value from the reader or returns null; the caller
/// fails the declaration unless the reader is then at its end.
/// </summary>
internal static class CssPropertyGrammars
{
    internal static Func<CssValueReader, CssValue?> Keywords(string names)
    {
        string[] allowed = names.Split(' ');
        return reader => CssGrammar.Keyword(reader, allowed);
    }

    // Those of them that Chrome also takes with the prefix -webkit-, and keeps the same meaning.
    private static Func<CssValueReader, CssValue?> WebkitKeywords(string names)
    {
        string[] allowed = names.Split(' ');
        return reader =>
        {
            const string Prefix = "-webkit-";
            if (reader.PeekKeyword() is not { } name || !name.StartsWith(Prefix, StringComparison.Ordinal))
                return null;
            string plain = name[Prefix.Length..];
            if (Array.IndexOf(allowed, plain) < 0)
                return null;
            reader.Next();
            return CssKeyword.Of(plain == "fill-available" ? "stretch" : plain);
        };
    }

    private static readonly Func<CssValueReader, CssValue?> WebkitSize = WebkitKeywords(
        "min-content max-content fit-content fill-available"
    );

    internal static readonly Func<CssValueReader, CssValue?> UnicodeBidi = Or(
        Keywords("normal embed isolate bidi-override isolate-override plaintext"),
        WebkitKeywords("isolate isolate-override plaintext")
    );

    internal static readonly Func<CssValueReader, CssValue?> RubyAlign = Keywords("space-around start center space-between");

    internal static readonly Func<CssValueReader, CssValue?> RubyPosition = Keywords("over under");

    // The names of SVG 1.1 (CSS Writing Modes 4 §3.2.1) are read as what they mean.
    internal static readonly Func<CssValueReader, CssValue?> WritingMode = Or(
        Keywords("horizontal-tb vertical-rl vertical-lr"),
        Renamed(("lr", "horizontal-tb"), ("lr-tb", "horizontal-tb"), ("rl", "horizontal-tb"), ("rl-tb", "horizontal-tb")),
        Renamed(("tb", "vertical-rl"), ("tb-rl", "vertical-rl"))
    );

    internal static readonly Func<CssValueReader, CssValue?> PrefixedWritingMode = Keywords(
        "horizontal-tb vertical-rl vertical-lr"
    );

    internal static readonly Func<CssValueReader, CssValue?> TextOrientation = Or(
        Keywords("mixed upright sideways"),
        Renamed(("sideways-right", "sideways"))
    );

    // As in Chrome, which does not take mixed by its own name here.
    internal static readonly Func<CssValueReader, CssValue?> PrefixedTextOrientation = Or(
        Keywords("upright sideways"),
        Renamed(("sideways-right", "sideways"), ("vertical-right", "mixed"))
    );

    // Old names of keywords, each read as the one it stands for.
    private static Func<CssValueReader, CssValue?> Renamed(params (string Name, string Keyword)[] names) =>
        reader =>
        {
            foreach ((string name, string keyword) in names)
                if (reader.TryKeyword(name))
                    return CssKeyword.Of(keyword);
            return null;
        };

    internal static Func<CssValueReader, CssValue?> Or(params Func<CssValueReader, CssValue?>[] grammars) =>
        reader =>
        {
            foreach (Func<CssValueReader, CssValue?> grammar in grammars)
            {
                int start = reader.Position;
                if (grammar(reader) is { } value)
                    return value;
                reader.Position = start;
            }
            return null;
        };

    internal static readonly Func<CssValueReader, CssValue?> Color = CssGrammar.Color;

    internal static readonly Func<CssValueReader, CssValue?> OutlineColor = Or(
        CssGrammar.Color,
        r => r.TryKeyword(CssSystemColor.FocusRing.Name) ? CssSystemColor.FocusRing : null
    );

    internal static readonly Func<CssValueReader, CssValue?> LengthPercentage = r => CssGrammar.LengthPercentage(r);

    internal static readonly Func<CssValueReader, CssValue?> NonNegativeLengthPercentage = r =>
        CssGrammar.LengthPercentage(r, nonNegative: true);

    // A plain number is in user units, which are CSS pixels (SVG 2 §13.5.2).
    internal static readonly Func<CssValueReader, CssValue?> StrokeWidth = r => UserLength(r, nonNegative: true);

    internal static readonly Func<CssValueReader, CssValue?> StrokeDashOffset = r => UserLength(r, nonNegative: false);

    private static CssNumeric? UserLength(CssValueReader reader, bool nonNegative) =>
        CssGrammar.LengthPercentage(reader, nonNegative)
        ?? (
            CssGrammar.Number(reader, nonNegative) is CssNumericLiteral number
                ? CssNumeric.Px(number.Value).WithText(CssValueWriter.Specified(number))
                : null
        );

    // Lengths with a comma, white space or both between them (SVG 2 §13.5.6).
    internal static CssValue? StrokeDashArray(CssValueReader reader)
    {
        if (reader.TryKeyword("none"))
            return CssKeyword.None;
        var dashes = new List<CssValue>();
        bool comma = false;
        while (UserLength(reader, nonNegative: true) is { } dash)
        {
            dashes.Add(dash);
            comma = reader.TryComma();
        }
        return dashes.Count == 0 || comma ? null : new CssValueList(dashes, CssSeparator.Comma);
    }

    internal static readonly Func<CssValueReader, CssValue?> Length = r => CssGrammar.Length(r);

    internal static readonly Func<CssValueReader, CssValue?> NonNegativeLength = r => CssGrammar.Length(r, nonNegative: true);

    internal static readonly Func<CssValueReader, CssValue?> NonNegativeNumber = r => CssGrammar.Number(r, nonNegative: true);

    internal static CssValue? IntegerValue(CssValueReader reader)
    {
        bool math = reader.Peek is CssFunction;
        if (CssGrammar.Integer(reader) is not { } integer)
            return null;
        CssNumericLiteral number = CssNumeric.Number(integer);
        return math ? number.WithText(CssValueWriter.Folded(number)) : number;
    }

    internal static CssValue? PositiveInteger(CssValueReader reader) =>
        IntegerValue(reader) is CssNumeric number && (!number.IsLiteral(out double value, out _) || value >= 1) ? number : null;

    private static readonly Func<CssValueReader, CssValue?> DisplayKeyword = Or(
        Keywords(
            "block inline inline-block flex inline-flex grid inline-grid flow-root table inline-table table-row table-cell "
                + "table-caption table-row-group table-header-group table-footer-group table-column table-column-group "
                + "list-item none contents ruby ruby-text -webkit-box -webkit-inline-box"
        ),
        WebkitKeywords("flex inline-flex")
    );

    // One keyword, or CSS Display 3's two-keyword form (an outer and an inner type, in either order), read as the
    // keyword it equals: `inline flex` is inline-flex.
    internal static CssValue? Display(CssValueReader reader)
    {
        int start = reader.Position;
        string? first = reader.PeekKeyword();
        if (first is null)
            return null;
        reader.Next();
        string? second = reader.PeekKeyword();
        if (second is not null && Display(first, second) is { } pair)
        {
            reader.Next();
            return CssKeyword.Of(pair);
        }
        reader.Position = start;
        return DisplayKeyword(reader);
    }

    private static string? Display(string first, string second)
    {
        (string outer, string inner) = first is "block" or "inline" ? (first, second) : (second, first);
        bool inline = outer == "inline";
        if (outer is not ("block" or "inline"))
            return outer == "list-item" && inner is "flow" or "block" ? "list-item" : null;
        return inner switch
        {
            "flow" => outer,
            "flow-root" => inline ? "inline-block" : "flow-root",
            "ruby" => inline ? "ruby" : "block ruby",
            "flex" => inline ? "inline-flex" : "flex",
            "grid" => inline ? "inline-grid" : "grid",
            "table" => inline ? "inline-table" : "table",
            "list-item" => inline ? null : "list-item",
            _ => null,
        };
    }

    // width, height: auto, a non-negative length or percentage, or an intrinsic size.
    internal static readonly Func<CssValueReader, CssValue?> Size = Or(
        Keywords("auto min-content max-content fit-content stretch"),
        NonNegativeLengthPercentage,
        WebkitSize
    );

    internal static readonly Func<CssValueReader, CssValue?> MaxSize = Or(
        Keywords("none min-content max-content fit-content stretch"),
        NonNegativeLengthPercentage,
        WebkitSize
    );

    internal static readonly Func<CssValueReader, CssValue?> Margin = Or(Keywords("auto"), LengthPercentage);
    internal static readonly Func<CssValueReader, CssValue?> ScrollPadding = Or(Keywords("auto"), NonNegativeLengthPercentage);

    internal static readonly Func<CssValueReader, CssValue?> Inset = Or(Keywords("auto"), LengthPercentage);

    internal static readonly Func<CssValueReader, CssValue?> LineWidth = Or(Keywords("thin medium thick"), NonNegativeLength);

    internal static readonly Func<CssValueReader, CssValue?> LineStyle = Keywords(
        "none hidden dotted dashed solid double groove ridge inset outset"
    );

    internal static readonly Func<CssValueReader, CssValue?> OutlineStyle = Keywords(
        "auto none dotted dashed solid double groove ridge inset outset"
    );

    internal static readonly Func<CssValueReader, CssValue?> ContainerType = Keywords("normal size inline-size");

    // CSS Containment 3 §3: the words in the order of the standard, whatever the page's is.
    internal static CssValue? Contain(CssValueReader reader)
    {
        if (CssGrammar.Keyword(reader, "none", "strict", "content") is { } alone)
            return alone;
        string? size = null;
        bool hasLayout = false;
        bool hasStyle = false;
        bool hasPaint = false;
        while (CssGrammar.Keyword(reader, "size", "inline-size", "layout", "style", "paint") is { Name: var name })
        {
            ref bool seen = ref hasLayout;
            if (name is "size" or "inline-size")
            {
                if (size is not null)
                    return null;
                size = name;
                continue;
            }
            if (name == "style")
                seen = ref hasStyle;
            else if (name == "paint")
                seen = ref hasPaint;
            if (seen)
                return null;
            seen = true;
        }
        var words = new List<CssValue>(4);
        if (size is not null)
            words.Add(CssKeyword.Of(size));
        if (hasLayout)
            words.Add(CssKeyword.Of("layout"));
        if (hasStyle)
            words.Add(CssKeyword.Of("style"));
        if (hasPaint)
            words.Add(CssKeyword.Of("paint"));
        return words.Count == 0 ? null : new CssValueList(words, CssSeparator.Space);
    }

    // CSS Overflow 4 §3.2: auto, or stable, with both-edges before or after it.
    internal static CssValue? ScrollbarGutter(CssValueReader reader)
    {
        if (reader.TryKeyword("auto"))
            return CssKeyword.Auto;
        bool isBoth = reader.TryKeyword("both-edges");
        if (!reader.TryKeyword("stable"))
            return null;
        isBoth = isBoth || reader.TryKeyword("both-edges");
        return isBoth
            ? new CssValueList([CssKeyword.Of("stable"), CssKeyword.Of("both-edges")], CssSeparator.Space)
            : CssKeyword.Of("stable");
    }

    internal static readonly Func<CssValueReader, CssValue?> ColumnWidth = Or(Keywords("auto"), NonNegativeLength);

    internal static readonly Func<CssValueReader, CssValue?> ColumnCount = Or(Keywords("auto"), PositiveInteger);

    // CSS Inline 3 §5.2: the edge over the text, then that under it, which one word may name both.
    internal static CssValue? TextBoxEdge(CssValueReader reader)
    {
        if (reader.TryKeyword("auto"))
            return CssKeyword.Auto;
        if (CssGrammar.Keyword(reader, "text", "cap", "ex") is not { } over)
            return null;
        CssValue? under = CssGrammar.Keyword(reader, "text", "alphabetic");
        if (under is null)
            return over is CssKeyword { Name: "text" } ? over : null;
        return new CssValueList([over, under], CssSeparator.Space);
    }

    // CSS Will Change 1 §2: any property name, known or not.
    internal static CssValue? WillChange(CssValueReader reader)
    {
        if (reader.TryKeyword("auto"))
            return CssKeyword.Auto;
        var names = new List<CssValue>();
        do
        {
            if (CssGrammar.CustomIdent(reader, NotChanging) is not { } name)
                return null;
            names.Add(new CssCustomIdent(name.ToLowerInvariant()));
        } while (reader.TryComma());
        return new CssValueList(names, CssSeparator.Comma);
    }

    private static readonly string[] NotChanging = ["will-change", "none", "all", "auto"];

    // CSS Conditional 5 §5.2: none, or the names a query may ask for.
    internal static CssValue? ContainerName(CssValueReader reader)
    {
        if (reader.TryKeyword("none"))
            return CssKeyword.Of("none");
        var names = new List<CssValue>();
        while (CssGrammar.CustomIdent(reader, ContainerQuery.NotNames) is { } name)
            names.Add(new CssCustomIdent(name));
        return names.Count == 0 ? null : new CssValueList(names, CssSeparator.Space);
    }

    // A corner's horizontal and vertical radius; one value is both.
    internal static CssValue? Radius(CssValueReader reader)
    {
        if (CssGrammar.LengthPercentage(reader, nonNegative: true) is not { } x)
            return null;
        CssNumeric y = CssGrammar.LengthPercentage(reader, nonNegative: true) ?? x;
        return new CssValueList([x, y], CssSeparator.Space);
    }

    internal static readonly Func<CssValueReader, CssValue?> Overflow = reader =>
        reader.TryKeyword("overlay")
            ? CssKeyword.Auto
            : CssGrammar.Keyword(reader, "visible", "hidden", "clip", "auto", "scroll");

    internal static readonly Func<CssValueReader, CssValue?> ZIndex = Or(Keywords("auto"), IntegerValue);

    internal static CssValue? AspectRatio(CssValueReader reader)
    {
        bool auto = reader.TryKeyword("auto");
        CssValue? ratio = Ratio(reader);
        if (!auto && ratio is not null)
            auto = reader.TryKeyword("auto");
        if (ratio is null)
            return auto ? CssKeyword.Auto : null;
        return auto ? new CssValueList([CssKeyword.Auto, ratio], CssSeparator.Space) : ratio;
    }

    private static CssValueList? Ratio(CssValueReader reader)
    {
        if (CssGrammar.Number(reader, nonNegative: true) is not { } width)
            return null;
        CssNumeric height = CssNumeric.Number(1);
        if (reader.TryDelim('/'))
        {
            if (CssGrammar.Number(reader, nonNegative: true) is not { } h)
                return null;
            height = h;
        }
        return new CssValueList([width, height], CssSeparator.Slash);
    }

    internal static readonly Func<CssValueReader, CssValue?> Opacity = r => CssGrammar.NumberPercentage(r);

    internal static readonly Func<CssValueReader, CssValue?> Cursor = CursorValue;

    private static readonly Func<CssValueReader, CssValue?> WebkitCursor = WebkitKeywords("grab grabbing zoom-in zoom-out");

    private static readonly string[] CursorKeywords =
    [
        .. (
            "auto default none context-menu help pointer progress wait cell crosshair text vertical-text alias copy "
            + "move no-drop not-allowed grab grabbing all-scroll col-resize row-resize n-resize e-resize s-resize "
            + "w-resize ne-resize nw-resize se-resize sw-resize ew-resize ns-resize nesw-resize nwse-resize zoom-in "
            + "zoom-out"
        ).Split(' '),
    ];

    // [<url> [<x> <y>]?,]* <keyword>
    private static CssValue? CursorValue(CssValueReader reader)
    {
        var items = new List<CssValue>();
        while (CssGrammar.File(reader) is { } url)
        {
            CssValue image = url;
            if (CssGrammar.Number(reader) is { } x)
            {
                if (CssGrammar.Number(reader) is not { } y)
                    return null;
                image = new CssValueList([url, x, y], CssSeparator.Space);
            }
            if (!reader.TryComma())
                return null;
            items.Add(image);
        }
        if ((CssGrammar.Keyword(reader, CursorKeywords) ?? WebkitCursor(reader)) is not { } keyword)
            return null;
        if (items.Count == 0)
            return keyword;
        items.Add(keyword);
        return new CssValueList(items, CssSeparator.Comma);
    }

    // normal | none | [<string> | <url> | open-quote | close-quote | no-open-quote | no-close-quote]+ [/ <string>+]?
    internal static CssValue? Content(CssValueReader reader)
    {
        if (CssGrammar.Keyword(reader, "normal", "none") is { } keyword)
            return keyword;
        var items = new List<CssValue>();
        while (
            (
                ContentText(reader)
                ?? CssGrammar.File(reader)
                ?? CssGrammar.Keyword(reader, "open-quote", "close-quote", "no-open-quote", "no-close-quote")
            )
                is { } item
        )
            items.Add(item);
        if (items.Count == 0)
            return null;
        var content = new CssValueList(items, CssSeparator.Space);
        if (!reader.TryDelim('/'))
            return content;
        var alternative = new List<CssValue>();
        while (ContentText(reader) is { } text)
            alternative.Add(text);
        return alternative.Count == 0
            ? null
            : new CssValueList([content, new CssValueList(alternative, CssSeparator.Space)], CssSeparator.Slash);
    }

    // A string, attr(), counter() or counters(): what the alternative text takes too.
    private static CssValue? ContentText(CssValueReader reader)
    {
        if (CssGrammar.String(reader) is { } text)
            return text;
        if (reader.Peek is not CssFunction function)
            return null;
        var arguments = new CssValueReader(function.Arguments);
        string name = CssValueReader.Lower(function.Name);
        IReadOnlyList<CssValue>? parsed = name switch
        {
            "attr" => Attribute(arguments),
            "counter" => Counter(arguments, isNested: false),
            "counters" => Counter(arguments, isNested: true),
            _ => null,
        };
        if (parsed is null || !arguments.AtEnd)
            return null;
        reader.Next();
        return new CssFunctionValue(name, parsed);
    }

    // attr(<name> raw-string?, <string>?): the attribute as text.
    private static List<CssValue>? Attribute(CssValueReader reader)
    {
        if (CssGrammar.CustomIdent(reader) is not { } name)
            return null;
        reader.TryKeyword("raw-string");
        List<CssValue> arguments = [new CssCustomIdent(name)];
        if (!reader.TryComma())
            return arguments;
        if (reader.AtEnd)
            return arguments;
        if (CssGrammar.String(reader) is not { } fallback)
            return null;
        arguments.Add(fallback);
        return arguments;
    }

    // counter(<name>, <style>?) and counters(<name>, <string>, <style>?); decimal, the style of none, is left out.
    private static List<CssValue>? Counter(CssValueReader reader, bool isNested)
    {
        if (CssGrammar.CustomIdent(reader) is not { } name)
            return null;
        List<CssValue> arguments = [new CssCustomIdent(name)];
        if (isNested)
        {
            if (!reader.TryComma() || CssGrammar.String(reader) is not { } separator)
                return null;
            arguments.Add(separator);
        }
        if (!reader.TryComma())
            return arguments;
        if (ListStyleType(reader) is not { } style || style is CssString)
            return null;
        if (style is not CssKeyword { Name: "decimal" })
            arguments.Add(style);
        return arguments;
    }

    // Names, each with the integer written after it or the one that stands for it.
    internal static Func<CssValueReader, CssValue?> Counters(int missing) =>
        reader =>
        {
            if (CssGrammar.Keyword(reader, "none") is { } none)
                return none;
            var items = new List<CssValue>();
            while (CssGrammar.CustomIdent(reader, "none") is { } name)
            {
                items.Add(new CssCustomIdent(name));
                items.Add(new CssNumericLiteral(CssGrammar.Integer(reader) ?? missing, CssUnit.None));
            }
            return items.Count == 0 ? null : new CssValueList(items, CssSeparator.Space);
        };

    internal static CssValue? Quotes(CssValueReader reader)
    {
        if (CssGrammar.Keyword(reader, "auto", "none") is { } keyword)
            return keyword;
        var items = new List<CssValue>();
        while (CssGrammar.String(reader) is { } text)
            items.Add(text);
        return items.Count == 0 || items.Count % 2 != 0 ? null : new CssValueList(items, CssSeparator.Space);
    }

    internal static CssValue? FitContentFunction(CssValueReader reader)
    {
        if (reader.Peek is not CssFunction function || !function.Name.Equals("fit-content", StringComparison.OrdinalIgnoreCase))
            return null;
        var arguments = new CssValueReader(function.Arguments);
        if (CssGrammar.LengthPercentage(arguments, nonNegative: true) is not { } limit || !arguments.AtEnd)
            return null;
        reader.Next();
        return new CssFunctionValue("fit-content", [limit]);
    }

    // Flexbox and alignment.

    internal static readonly Func<CssValueReader, CssValue?> FlexDirection = Keywords("row row-reverse column column-reverse");

    internal static readonly Func<CssValueReader, CssValue?> WhiteSpaceCollapse = Keywords(
        "collapse preserve preserve-breaks break-spaces"
    );

    internal static readonly Func<CssValueReader, CssValue?> TextWrapMode = Keywords("wrap nowrap");

    internal static readonly Func<CssValueReader, CssValue?> TextWrapStyle = Keywords("auto balance pretty stable");

    internal static readonly Func<CssValueReader, CssValue?> FlexWrap = Keywords("nowrap wrap wrap-reverse");

    internal static readonly Func<CssValueReader, CssValue?> FlexBasis = Or(
        Keywords("content auto min-content max-content fit-content stretch"),
        NonNegativeLengthPercentage
    );

    private const string ContentPositions = "center start end flex-start flex-end";
    private const string SelfPositions = "center start end self-start self-end flex-start flex-end";

    // [first | last]? baseline, as one keyword: `first baseline` is `baseline`.
    private static CssKeyword? Baseline(CssValueReader reader)
    {
        int start = reader.Position;
        string? prefix = CssGrammar.Keyword(reader, "first", "last")?.Name;
        if (reader.TryKeyword("baseline"))
            return CssKeyword.Of(prefix == "last" ? "last baseline" : "baseline");
        reader.Position = start;
        return null;
    }

    // Chrome has no last baseline for content.
    private static CssKeyword? FirstBaseline(CssValueReader reader)
    {
        int start = reader.Position;
        if (Baseline(reader) is { Name: "baseline" } baseline)
            return baseline;
        reader.Position = start;
        return null;
    }

    // [safe | unsafe]? <position>, as one keyword with its prefix.
    private static Func<CssValueReader, CssValue?> Positional(string positions)
    {
        string[] allowed = positions.Split(' ');
        return reader =>
        {
            int start = reader.Position;
            string? overflow = CssGrammar.Keyword(reader, "safe", "unsafe")?.Name;
            if (CssGrammar.Keyword(reader, allowed) is not { } position)
            {
                reader.Position = start;
                return null;
            }
            return overflow is null ? position : CssKeyword.Of($"{overflow} {position.Name}");
        };
    }

    internal static readonly Func<CssValueReader, CssValue?> JustifyContent = Or(
        Keywords("normal space-between space-around space-evenly stretch"),
        Positional(ContentPositions + " left right")
    );

    internal static readonly Func<CssValueReader, CssValue?> AlignContent = Or(
        Keywords("normal space-between space-around space-evenly stretch"),
        FirstBaseline,
        Positional(ContentPositions)
    );

    internal static readonly Func<CssValueReader, CssValue?> JustifyItems = Or(
        Keywords("normal stretch"),
        Baseline,
        LegacyItems,
        Positional(SelfPositions + " left right")
    );

    private static CssKeyword? LegacyItems(CssValueReader reader)
    {
        int start = reader.Position;
        CssKeyword? side = CssGrammar.Keyword(reader, "left", "right", "center");
        if (!reader.TryKeyword("legacy"))
        {
            reader.Position = start;
            return null;
        }
        side ??= CssGrammar.Keyword(reader, "left", "right", "center");
        return CssKeyword.Of(side is null ? "legacy" : $"legacy {side.Name}");
    }

    internal static readonly Func<CssValueReader, CssValue?> AlignItems = Or(
        Keywords("normal stretch"),
        Baseline,
        Positional(SelfPositions)
    );

    internal static readonly Func<CssValueReader, CssValue?> JustifySelf = Or(
        Keywords("auto normal stretch"),
        Baseline,
        Positional(SelfPositions + " left right")
    );

    internal static readonly Func<CssValueReader, CssValue?> AlignSelf = Or(
        Keywords("auto normal stretch"),
        Baseline,
        Positional(SelfPositions)
    );

    internal static readonly Func<CssValueReader, CssValue?> Gap = Or(Keywords("normal"), NonNegativeLengthPercentage);

    internal static readonly Func<CssValueReader, CssValue?> Perspective = Or(Keywords("none"), NonNegativeLength);

    // Tables and lists.

    internal static CssValue? BorderSpacing(CssValueReader reader)
    {
        if (CssGrammar.Length(reader, nonNegative: true) is not { } x)
            return null;
        CssNumeric y = CssGrammar.Length(reader, nonNegative: true) ?? x;
        return new CssValueList([x, y], CssSeparator.Space);
    }

    internal static readonly Func<CssValueReader, CssValue?> VerticalAlign = Or(
        Keywords("baseline sub super text-top text-bottom middle top bottom -webkit-baseline-middle"),
        LengthPercentage
    );

    internal static readonly Func<CssValueReader, CssValue?> ListStyleType = Or(
        Keywords(
            "disc circle square decimal decimal-leading-zero lower-alpha upper-alpha lower-latin upper-latin "
                + "lower-roman upper-roman none"
        ),
        r => CssGrammar.String(r),
        r => CssGrammar.CustomIdent(r, "none") is { } name ? new CssCustomIdent(name) : null
    );

    internal static readonly Func<CssValueReader, CssValue?> ImageOrNone = Or(Keywords("none"), CssGrammar.Image);

    // Backgrounds.

    internal static CssValue? BackgroundSize(CssValueReader reader)
    {
        if (CssGrammar.Keyword(reader, "cover", "contain") is { } keyword)
            return keyword;
        CssValue? width = (CssValue?)CssGrammar.LengthPercentage(reader, nonNegative: true) ?? CssGrammar.Keyword(reader, "auto");
        if (width is null)
            return null;
        CssValue height =
            (CssValue?)CssGrammar.LengthPercentage(reader, nonNegative: true)
            ?? CssGrammar.Keyword(reader, "auto")
            ?? CssKeyword.Auto;
        return new CssValueList([width, height], CssSeparator.Space);
    }

    internal static CssValue? BackgroundRepeat(CssValueReader reader)
    {
        CssKeyword repeat = CssKeyword.Of("repeat");
        CssKeyword noRepeat = CssKeyword.Of("no-repeat");
        if (reader.TryKeyword("repeat-x"))
            return new CssValueList([repeat, noRepeat], CssSeparator.Space);
        if (reader.TryKeyword("repeat-y"))
            return new CssValueList([noRepeat, repeat], CssSeparator.Space);
        string[] styles = ["repeat", "space", "round", "no-repeat"];
        if (CssGrammar.Keyword(reader, styles) is not { } x)
            return null;
        CssKeyword y = CssGrammar.Keyword(reader, styles) ?? x;
        return new CssValueList([x, y], CssSeparator.Space);
    }

    internal static readonly Func<CssValueReader, CssValue?> VisualBox = Keywords("border-box padding-box content-box");

    internal static readonly Func<CssValueReader, CssValue?> BackgroundClip = Keywords("border-box padding-box content-box text");

    internal static readonly Func<CssValueReader, CssValue?> Attachment = Keywords("scroll fixed local");

    // background-position-x and -y: center, or an edge with an optional offset, or an offset.
    internal static Func<CssValueReader, CssValue?> PositionAxis(bool horizontal)
    {
        string near = horizontal ? "left" : "top";
        string far = horizontal ? "right" : "bottom";
        return reader =>
        {
            if (reader.TryKeyword("center"))
                return CssGrammar.Edge("center");
            string? edge = CssGrammar.Keyword(reader, near, far)?.Name;
            CssNumeric? offset = CssGrammar.LengthPercentage(reader);
            if (edge is null)
                return offset;
            return offset is null ? CssGrammar.Edge(edge) : CssGrammar.FromEdge(edge, offset);
        };
    }

    internal static Func<CssValueReader, CssValue?> CommaList(Func<CssValueReader, CssValue?> item) =>
        reader => CssGrammar.CommaList(reader, item);

    // Effects.

    // inset? && <length>{2,4} && <color>?  (text shadows: no inset, at most three lengths)
    internal static CssShadow? Shadow(CssValueReader reader, bool box)
    {
        bool inset = false;
        CssColorValue? color = null;
        List<CssNumeric>? lengths = null;
        for (int part = 0; part < 3; part++)
        {
            if (box && !inset && reader.TryKeyword("inset"))
            {
                inset = true;
            }
            else if (color is null && CssGrammar.Color(reader) is { } c)
            {
                color = c;
            }
            else if (lengths is null && CssGrammar.Length(reader) is { } x)
            {
                lengths = [x];
                if (CssGrammar.Length(reader) is not { } y)
                    return null;
                lengths.Add(y);
                if (CssGrammar.Length(reader, nonNegative: true) is { } blur)
                {
                    lengths.Add(blur);
                    if (box && CssGrammar.Length(reader) is { } spread)
                        lengths.Add(spread);
                }
            }
            else
            {
                break;
            }
        }
        if (lengths is null)
            return null;
        return new CssShadow(
            lengths[0],
            lengths[1],
            lengths.Count > 2 ? lengths[2] : CssNumeric.Zero,
            lengths.Count > 3 ? lengths[3] : CssNumeric.Zero,
            color ?? CssCurrentColor.Instance,
            inset
        );
    }

    internal static readonly Func<CssValueReader, CssValue?> BoxShadow = Or(
        Keywords("none"),
        CommaList(r => Shadow(r, box: true))
    );

    internal static readonly Func<CssValueReader, CssValue?> TextShadow = Or(
        Keywords("none"),
        CommaList(r => Shadow(r, box: false))
    );

    internal const string BlendModes =
        "normal multiply screen overlay darken lighten color-dodge color-burn hard-light soft-light difference exclusion "
        + "hue saturation color luminosity plus-lighter";

    // A <filter-function> list. A url() names an svg filter, which nothing draws, so that the declaration is reported.
    internal static CssValue? Filter(CssValueReader reader)
    {
        if (reader.TryKeyword("none"))
            return CssKeyword.None;
        var functions = new List<CssValue>();
        while (FilterFunction(reader) is { } function)
            functions.Add(function);
        return functions.Count == 0 ? null : new CssValueList(functions, CssSeparator.Space);
    }

    private static CssFunctionValue? FilterFunction(CssValueReader reader)
    {
        if (reader.Peek is not CssFunction function)
            return null;
        string name = CssValueReader.Lower(function.Name);
        var arguments = new CssValueReader(function.Arguments);
        CssValue? value;
        switch (name)
        {
            case "blur":
                value = CssGrammar.Length(arguments, nonNegative: true);
                break;
            case "hue-rotate":
                value = CssGrammar.Angle(arguments, unitlessZero: true);
                break;
            case "drop-shadow":
                value = Shadow(arguments, box: false);
                if (value is null)
                    return null;
                break;
            case "brightness" or "contrast" or "saturate":
                value = Amount(arguments, isShare: false);
                break;
            case "grayscale" or "sepia" or "invert" or "opacity":
                value = Amount(arguments, isShare: true);
                break;
            default:
                return null;
        }
        if (!arguments.AtEnd)
            return null;
        reader.Next();
        return new CssFunctionValue(name, value is null ? [] : [value]);
    }

    private static CssNumeric? Amount(CssValueReader reader, bool isShare)
    {
        if (CssGrammar.NumberOrPercentage(reader) is not { } amount)
            return null;
        return isShare && amount.IsLiteral(out double value, out CssUnit unit) && value > (unit == CssUnit.Percent ? 100 : 1)
            ? (unit == CssUnit.Percent ? CssNumeric.Percent(100) : CssNumeric.Number(1))
            : amount;
    }

    internal static readonly Func<CssValueReader, CssValue?> MaskClip = Keywords("border-box padding-box content-box no-clip");

    // With the names the prefixed property had for the same.
    internal static readonly Func<CssValueReader, CssValue?> MaskComposite = Keywords(
        "add subtract intersect exclude source-over source-out source-in xor"
    );

    // A mask read by its luminance is not drawn, so that asking for one is reported.
    internal static readonly Func<CssValueReader, CssValue?> MaskMode = Keywords("match-source alpha");

    internal static CssValue? Transform(CssValueReader reader)
    {
        if (reader.TryKeyword("none"))
            return CssKeyword.None;
        var functions = new List<CssValue>();
        while (TransformFunction(reader) is { } function)
            functions.Add(function);
        return functions.Count == 0 ? null : new CssValueList(functions, CssSeparator.Space);
    }

    // The 2D transform functions, and the 3D ones whose 2D part is exact (a z translation or scale has no 2D effect).
    private static CssFunctionValue? TransformFunction(CssValueReader reader)
    {
        if (reader.Peek is not CssFunction function)
            return null;
        string name = CssValueReader.Lower(function.Name);
        var arguments = new CssValueReader(function.Arguments);
        Func<CssValueReader, CssValue?> lp = r => CssGrammar.LengthPercentage(r);
        Func<CssValueReader, CssValue?> length = r => CssGrammar.Length(r);
        Func<CssValueReader, CssValue?> number = r => CssGrammar.NumberPercentage(r);
        Func<CssValueReader, CssValue?> angle = r => CssGrammar.Angle(r, unitlessZero: true);
        List<CssValue>? values = name switch
        {
            "matrix" => Arguments(arguments, 6, 6, r => CssGrammar.Number(r)),
            "translate" => Arguments(arguments, 1, 2, lp),
            "translatex" or "translatey" => Arguments(arguments, 1, 1, lp),
            "translatez" => Arguments(arguments, 1, 1, length),
            "translate3d" => Arguments(arguments, 3, 3, lp, lp, length),
            "scale" => Arguments(arguments, 1, 2, number),
            "scalex" or "scaley" or "scalez" => Arguments(arguments, 1, 1, number),
            "scale3d" => Arguments(arguments, 3, 3, number),
            "rotate" or "rotatez" => Arguments(arguments, 1, 1, angle),
            "skew" => Arguments(arguments, 1, 2, angle),
            "skewx" or "skewy" => Arguments(arguments, 1, 1, angle),
            _ => null,
        };
        if (values is null)
            return null;
        reader.Next();
        return new CssFunctionValue(name, values);
    }

    // Comma-separated arguments: `minimum` to `maximum` of them, each by its grammar (the last one repeats).
    private static List<CssValue>? Arguments(
        CssValueReader reader,
        int minimum,
        int maximum,
        params Func<CssValueReader, CssValue?>[] grammars
    )
    {
        var values = new List<CssValue>();
        do
        {
            if (values.Count == maximum)
                return null;
            if (grammars[Math.Min(values.Count, grammars.Length - 1)](reader) is not { } value)
                return null;
            values.Add(value);
        } while (reader.TryComma());
        return reader.AtEnd && values.Count >= minimum ? values : null;
    }

    // [<x> <y>? <z length>?] with keywords in either order, as position takes them.
    internal static CssValue? TransformOrigin(CssValueReader reader)
    {
        if (CssGrammar.Position(reader) is not { } position)
            return null;
        CssNumeric z = CssGrammar.Length(reader) ?? CssNumeric.Zero;
        return new CssValueList([position.X, position.Y, z], CssSeparator.Space);
    }

    internal static CssValue? Translate(CssValueReader reader)
    {
        if (reader.TryKeyword("none"))
            return CssKeyword.None;
        if (CssGrammar.LengthPercentage(reader) is not { } x)
            return null;
        CssNumeric y = CssGrammar.LengthPercentage(reader) ?? CssNumeric.Zero;
        CssNumeric z = CssGrammar.Length(reader) ?? CssNumeric.Zero;
        return new CssValueList([x, y, z], CssSeparator.Space);
    }

    internal static CssValue? Scale(CssValueReader reader)
    {
        if (reader.TryKeyword("none"))
            return CssKeyword.None;
        if (CssGrammar.NumberPercentage(reader) is not { } x)
            return null;
        CssNumeric y = CssGrammar.NumberPercentage(reader) ?? x;
        CssNumeric z = CssGrammar.NumberPercentage(reader) ?? CssNumeric.Number(1);
        return new CssValueList([x, y, z], CssSeparator.Space);
    }

    // none | <angle> | z <angle> | <angle> z: a rotation about another axis is 3D.
    internal static CssValue? Rotate(CssValueReader reader)
    {
        if (reader.TryKeyword("none"))
            return CssKeyword.None;
        bool axis = reader.TryKeyword("z");
        if (CssGrammar.Angle(reader) is not { } angle)
            return null;
        if (!axis)
            reader.TryKeyword("z");
        return angle;
    }

    // none | inset(<lp>{1,4} [round <border-radius>]?) || <geometry-box>
    internal static CssValue? ClipPath(CssValueReader reader)
    {
        if (reader.TryKeyword("none"))
            return CssKeyword.None;
        if (CssGrammar.Url(reader) is { } reference)
            return reference;
        string[] boxes = ["border-box", "padding-box", "content-box", "margin-box", "fill-box", "stroke-box", "view-box"];
        CssKeyword? box = CssGrammar.Keyword(reader, boxes);
        CssFunctionValue? shape = BasicShape(reader);
        box ??= CssGrammar.Keyword(reader, boxes);
        if (shape is null)
            return box;
        // The border box is what a shape is measured against anyway.
        return box is null or { Name: "border-box" } ? shape : new CssValueList([shape, box], CssSeparator.Space);
    }

    // CSS Shapes 1 §3.1. Values are kept as Chrome computes them: rect() and xywh() as the inset() they are.
    private static CssFunctionValue? BasicShape(CssValueReader reader)
    {
        if (reader.Peek is not CssFunction function)
            return null;
        var arguments = new CssValueReader(function.Arguments);
        CssFunctionValue? shape = CssValueReader.Lower(function.Name) switch
        {
            "inset" => InsetShape(arguments),
            "rect" => RectShape(arguments),
            "xywh" => BoxShape(arguments),
            "circle" => RoundShape("circle", 1, arguments),
            "ellipse" => RoundShape("ellipse", 2, arguments),
            "polygon" => PolygonShape(arguments),
            "path" => PathShape(arguments),
            _ => null,
        };
        if (shape is null || !arguments.AtEnd)
            return null;
        reader.Next();
        return shape;
    }

    // The radii, each a length or a side to reach to, and where the centre is when it is given.
    private static CssFunctionValue? RoundShape(string name, int count, CssValueReader arguments)
    {
        var radii = new List<CssValue>(count);
        while (
            radii.Count < count
            && (
                (CssValue?)CssGrammar.Keyword(arguments, "closest-side", "farthest-side")
                ?? CssGrammar.LengthPercentage(arguments, nonNegative: true)
            )
                is { } radius
        )
            radii.Add(radius);
        if (radii.Count == 0)
            radii.AddRange(Enumerable.Repeat(CssKeyword.Of("closest-side"), count));
        else if (radii.Count != count)
            return null;
        var values = new List<CssValue> { new CssValueList(radii, CssSeparator.Space) };
        if (arguments.TryKeyword("at"))
        {
            if (CssGrammar.Position(arguments) is not { } centre)
                return null;
            values.Add(centre);
        }
        return new CssFunctionValue(name, values);
    }

    private static CssFunctionValue? PolygonShape(CssValueReader arguments)
    {
        var values = new List<CssValue>();
        if (!TryFillRule(arguments, values))
            return null;
        do
        {
            if (CssGrammar.LengthPercentage(arguments) is not { } x || CssGrammar.LengthPercentage(arguments) is not { } y)
                return null;
            values.Add(new CssValueList([x, y], CssSeparator.Space));
        } while (arguments.TryComma());
        return new CssFunctionValue("polygon", values);
    }

    private static CssFunctionValue? PathShape(CssValueReader arguments)
    {
        var values = new List<CssValue>();
        if (!TryFillRule(arguments, values) || CssGrammar.String(arguments) is not { } data)
            return null;
        if (!data.Text.AsSpan().TrimStart().StartsWith("m", StringComparison.OrdinalIgnoreCase))
            return null;
        values.Add(data);
        return new CssFunctionValue("path", values);
    }

    // nonzero, which is what none says, is not kept.
    private static bool TryFillRule(CssValueReader arguments, List<CssValue> values)
    {
        if (CssGrammar.Keyword(arguments, "nonzero", "evenodd") is not { } rule)
            return true;
        if (rule.Name == "evenodd")
            values.Add(rule);
        return arguments.TryComma();
    }

    // From the top and left edges, where auto is the box's own edge.
    private static CssFunctionValue? RectShape(CssValueReader arguments)
    {
        var offsets = new CssNumeric[4];
        for (int i = 0; i < 4; i++)
        {
            if (arguments.TryKeyword("auto"))
                offsets[i] = CssNumeric.Percent(0);
            else if (CssGrammar.LengthPercentage(arguments) is { } edge)
                offsets[i] = i is 1 or 2 ? Beyond(edge) : edge;
            else
                return null;
        }
        return Rounded(offsets, arguments);
    }

    private static CssFunctionValue? BoxShape(CssValueReader arguments)
    {
        if (
            CssGrammar.LengthPercentage(arguments) is not { } x
            || CssGrammar.LengthPercentage(arguments) is not { } y
            || CssGrammar.LengthPercentage(arguments, nonNegative: true) is not { } width
            || CssGrammar.LengthPercentage(arguments, nonNegative: true) is not { } height
        )
            return null;
        return Rounded([y, Beyond(x, width), Beyond(y, height), x], arguments);
    }

    // What is left of the whole after the given lengths.
    private static CssNumeric Beyond(params ReadOnlySpan<CssNumeric> lengths)
    {
        if (lengths is [CssNumericLiteral { Unit: CssUnit.Percent } percent])
            return CssNumeric.Percent(100 - percent.Value);
        var terms = new List<CssNumeric> { CssNumeric.Percent(100) };
        foreach (CssNumeric length in lengths)
            terms.Add(new CssNumericProduct(length, -1));
        return new CssNumericSum(terms, CssNumericKind.LengthPercentage);
    }

    private static CssFunctionValue? InsetShape(CssValueReader arguments)
    {
        var offsets = new List<CssValue>();
        while (offsets.Count < 4 && CssGrammar.LengthPercentage(arguments) is { } offset)
            offsets.Add(offset);
        if (offsets.Count == 0)
            return null;
        return Rounded(CssShorthands.Box(offsets), arguments);
    }

    private static CssFunctionValue? Rounded(IReadOnlyList<CssValue> offsets, CssValueReader arguments)
    {
        var values = new List<CssValue> { new CssValueList(offsets, CssSeparator.Space) };
        if (arguments.TryKeyword("round"))
        {
            if (CssShorthands.BorderRadiusValues(arguments) is not { } radii)
                return null;
            values.Add(new CssValueList(radii, CssSeparator.Space));
        }
        return new CssFunctionValue("inset", values);
    }

    // auto | rect(<top>, <right>, <bottom>, <left>), commas optional, each a length or auto.
    internal static CssValue? Clip(CssValueReader reader)
    {
        if (reader.TryKeyword("auto"))
            return CssKeyword.Auto;
        if (reader.Peek is not CssFunction function || !function.Name.Equals("rect", StringComparison.OrdinalIgnoreCase))
            return null;
        var arguments = new CssValueReader(function.Arguments);
        bool commas = function.Arguments.Any(v => v is CssToken { Kind: CssTokenKind.Comma });
        var edges = new List<CssValue>(4);
        for (int i = 0; i < 4; i++)
        {
            if (i > 0 && commas && !arguments.TryComma())
                return null;
            if (((CssValue?)CssGrammar.Keyword(arguments, "auto") ?? CssGrammar.Length(arguments)) is not { } edge)
                return null;
            edges.Add(edge);
        }
        if (!arguments.AtEnd)
            return null;
        reader.Next();
        return new CssFunctionValue("rect", edges);
    }

    // Fonts and text.

    private static readonly string[] GenericFamilies =
    [
        "serif",
        "sans-serif",
        "monospace",
        "cursive",
        "fantasy",
        "system-ui",
        "ui-serif",
        "ui-sans-serif",
        "ui-monospace",
        "ui-rounded",
        "math",
        "emoji",
        "fangsong",
    ];

    // A family: a string, a generic keyword alone, or identifiers joined by single spaces.
    internal static CssValue? FontFamily(CssValueReader reader, bool allowGeneric)
    {
        if (CssGrammar.String(reader) is { } quoted)
            return quoted;
        int start = reader.Position;
        var words = new List<string>();
        while (reader.Peek is CssToken { Kind: CssTokenKind.Ident } word)
        {
            string lower = CssValueReader.Lower(word.Value);
            if (lower is "inherit" or "initial" or "unset" or "revert" or "revert-layer" or "default")
            {
                reader.Position = start;
                return null;
            }
            words.Add(word.Value);
            reader.Next();
        }
        if (words.Count == 0)
            return null;
        if (words.Count == 1)
        {
            string lower = CssValueReader.Lower(words[0]);
            if (Array.IndexOf(GenericFamilies, lower) >= 0)
                return allowGeneric ? CssKeyword.Of(lower) : null;
        }
        return new CssString(string.Join(" ", words));
    }

    internal static readonly Func<CssValueReader, CssValue?> FontFamilyList = CommaList(r => FontFamily(r, allowGeneric: true));

    internal static readonly Func<CssValueReader, CssValue?> FontSize = Or(
        Keywords("xx-small x-small small medium large x-large xx-large xxx-large larger smaller"),
        NonNegativeLengthPercentage
    );

    internal static CssValue? FontWeight(CssValueReader reader)
    {
        if (CssGrammar.Keyword(reader, "normal", "bold", "bolder", "lighter") is { } keyword)
            return keyword;
        return FontWeightNumber(reader);
    }

    private static CssNumeric? FontWeightNumber(CssValueReader reader)
    {
        int start = reader.Position;
        bool literal = reader.Peek is CssToken;
        if (CssGrammar.Number(reader) is not { } weight)
            return null;
        if (literal && weight is CssNumericLiteral { Value: < 1 or > 1000 })
        {
            reader.Position = start;
            return null;
        }
        return weight;
    }

    internal static CssValue? FontStyle(CssValueReader reader)
    {
        if (CssGrammar.Keyword(reader, "normal", "italic") is { } keyword)
            return keyword;
        if (!reader.TryKeyword("oblique"))
            return null;
        int start = reader.Position;
        bool literal = reader.Peek is CssToken;
        if (CssGrammar.Angle(reader) is not { } angle)
            return CssKeyword.Of("oblique");
        if (literal && angle is CssNumericLiteral { Value: < -90 or > 90 })
        {
            reader.Position = start;
            return null;
        }
        return new CssValueList([CssKeyword.Of("oblique"), angle], CssSeparator.Space);
    }

    internal static readonly Func<CssValueReader, CssValue?> FontVariantCaps = Keywords(
        "normal small-caps all-small-caps petite-caps all-petite-caps unicase titling-caps"
    );

    internal static readonly string[][] NumericGroups =
    [
        ["lining-nums", "oldstyle-nums"],
        ["proportional-nums", "tabular-nums"],
        ["diagonal-fractions", "stacked-fractions"],
        ["ordinal"],
        ["slashed-zero"],
    ];

    internal static readonly string[][] LigatureGroups =
    [
        ["common-ligatures", "no-common-ligatures"],
        ["discretionary-ligatures", "no-discretionary-ligatures"],
        ["historical-ligatures", "no-historical-ligatures"],
        ["contextual", "no-contextual"],
    ];

    internal static Func<CssValueReader, CssValue?> KeywordGroups(string[][] groups, string alone) =>
        reader =>
        {
            if (CssGrammar.Keyword(reader, alone.Split(' ')) is { } keyword)
                return keyword;
            return GroupKeywords(reader, groups);
        };

    // One keyword of each group at most, in any order.
    internal static CssValue? GroupKeywords(CssValueReader reader, string[][] groups)
    {
        var used = new bool[groups.Length];
        var keywords = new List<CssValue>();
        while (reader.PeekKeyword() is { } name)
        {
            int group = Array.FindIndex(groups, g => Array.IndexOf(g, name) >= 0);
            if (group < 0 || used[group])
                break;
            used[group] = true;
            keywords.Add(CssKeyword.Of(name));
            reader.Next();
        }
        return keywords.Count switch
        {
            0 => null,
            1 => keywords[0],
            _ => new CssValueList(keywords, CssSeparator.Space),
        };
    }

    internal static readonly Func<CssValueReader, CssValue?> FontVariantNumeric = KeywordGroups(NumericGroups, "normal");

    internal static readonly Func<CssValueReader, CssValue?> FontVariantLigatures = KeywordGroups(LigatureGroups, "normal none");

    // normal | [stylistic(<name>) || historical-forms || styleset(<name>#) || character-variant(<name>#) || swash(<name>)
    // || ornaments(<name>) || annotation(<name>)], with names that @font-feature-values gives numbers to.
    internal static CssValue? FontVariantAlternates(CssValueReader reader)
    {
        if (reader.TryKeyword("normal"))
            return CssKeyword.Normal;
        var found = new List<CssValue>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        while (true)
        {
            if (CssGrammar.Keyword(reader, "historical-forms") is { } historical)
            {
                if (found.Contains(historical))
                    return null;
                found.Add(historical);
                continue;
            }
            if (reader.Peek is not CssFunction function)
                break;
            string name = CssValueReader.Lower(function.Name);
            bool isList = name is "styleset" or "character-variant";
            if (!isList && name is not ("stylistic" or "swash" or "ornaments" or "annotation"))
                break;
            var arguments = new CssValueReader(function.Arguments);
            CssValue? given = CssGrammar.CommaList(
                arguments,
                r => CssGrammar.CustomIdent(r) is { } ident ? new CssCustomIdent(ident) : null
            );
            if (
                given is not CssValueList { Items: var items }
                || !arguments.AtEnd
                || !isList && items.Count > 1
                || !names.Add(name)
            )
                return null;
            reader.Next();
            found.Add(new CssFunctionValue(name, items));
        }
        return found.Count switch
        {
            0 => null,
            1 => found[0],
            _ => new CssValueList(found, CssSeparator.Space),
        };
    }

    // normal | [<string> <number>]#, each tag as those of the features.
    internal static CssValue? FontVariationSettings(CssValueReader reader)
    {
        if (reader.TryKeyword("normal"))
            return CssKeyword.Normal;
        return CssGrammar.CommaList(
            reader,
            r =>
                Tag(r) is { } tag && CssGrammar.Number(r) is { } value ? new CssValueList([tag, value], CssSeparator.Space) : null
        );
    }

    private static CssString? Tag(CssValueReader reader) =>
        CssGrammar.String(reader) is { Text.Length: 4 } tag && !tag.Text.Any(c => c is < ' ' or > '~') ? tag : null;

    // normal | [<string> [<integer [0,∞]> | on | off]?]#, each tag four printable ASCII characters.
    internal static CssValue? FontFeatureSettings(CssValueReader reader)
    {
        if (reader.TryKeyword("normal"))
            return CssKeyword.Normal;
        return CssGrammar.CommaList(
            reader,
            r =>
            {
                if (Tag(r) is not { } tag)
                    return null;
                CssNumeric value = CssNumeric.Number(1);
                if (r.TryKeyword("off"))
                    value = CssNumeric.Number(0);
                else if (!r.TryKeyword("on") && CssGrammar.Integer(r, minimum: 0) is { } setting)
                    value = CssNumeric.Number(setting);
                return new CssValueList([tag, value], CssSeparator.Space);
            }
        );
    }

    internal static readonly Func<CssValueReader, CssValue?> FontStretchKeyword = Keywords(
        "normal ultra-condensed extra-condensed condensed semi-condensed semi-expanded expanded extra-expanded "
            + "ultra-expanded"
    );

    internal static readonly Func<CssValueReader, CssValue?> FontStretch = Or(
        FontStretchKeyword,
        r => CssGrammar.Numeric(r, k => k == CssNumericKind.Percentage, nonNegative: true)
    );

    internal static readonly Func<CssValueReader, CssValue?> LineHeight = Or(
        Keywords("normal"),
        NonNegativeNumber,
        NonNegativeLengthPercentage
    );

    internal static readonly Func<CssValueReader, CssValue?> Spacing = Or(Keywords("normal"), LengthPercentage);

    internal static readonly Func<CssValueReader, CssValue?> TextAlign = Keywords(
        "start end left right center justify match-parent -webkit-match-parent -webkit-center -webkit-left -webkit-right "
            + "-internal-center"
    );

    internal static CssValue? TextIndent(CssValueReader reader)
    {
        var items = new List<CssValue>();
        CssNumeric? length = null;
        for (int i = 0; i < 3; i++)
        {
            if (length is null && CssGrammar.LengthPercentage(reader) is { } l)
                length = l;
            else if (CssGrammar.Keyword(reader, "hanging", "each-line") is { } keyword && !items.Contains(keyword))
                items.Add(keyword);
            else
                break;
        }
        if (length is null)
            return null;
        return items.Count == 0 ? length : new CssValueList([length, .. items], CssSeparator.Space);
    }

    private static readonly string[] DecorationLines = ["underline", "overline", "line-through", "blink"];

    private static readonly string[][] DecorationLineGroups = [.. DecorationLines.Select(line => new[] { line })];

    // The lines are kept in one order, whichever they are written in.
    internal static CssValue? TextDecorationLine(CssValueReader reader)
    {
        if (reader.TryKeyword("none"))
            return CssKeyword.None;
        CssValue? lines = GroupKeywords(reader, DecorationLineGroups);
        return lines is CssValueList list
            ? new CssValueList(
                [.. list.Items.OrderBy(line => Array.IndexOf(DecorationLines, ((CssKeyword)line).Name))],
                CssSeparator.Space
            )
            : lines;
    }

    internal static readonly Func<CssValueReader, CssValue?> TextDecorationStyle = Keywords("solid double dotted dashed wavy");

    internal static readonly Func<CssValueReader, CssValue?> TextDecorationThickness = Or(
        Keywords("auto from-font"),
        LengthPercentage
    );

    internal static readonly Func<CssValueReader, CssValue?> TabSize = Or(NonNegativeNumber, NonNegativeLength);

    internal static readonly Func<CssValueReader, CssValue?> LineClamp = Or(
        Keywords("none"),
        r => CssGrammar.Integer(r, minimum: 1) is { } lines ? CssNumeric.Number(lines) : null
    );

    // Animations.

    internal static CssValue? Easing(CssValueReader reader)
    {
        if (
            CssGrammar.Keyword(reader, "linear", "ease", "ease-in", "ease-out", "ease-in-out", "step-start", "step-end") is
            { } keyword
        )
            return keyword;
        if (reader.Peek is not CssFunction function)
            return null;
        string name = CssValueReader.Lower(function.Name);
        var arguments = new CssValueReader(function.Arguments);
        List<CssValue>? values = null;
        if (name == "cubic-bezier")
        {
            values = Arguments(arguments, 4, 4, r => CssGrammar.Number(r));
            // The x coordinates are times, so they stay within the animation.
            if (values is not null && (OutsideUnit(values[0]) || OutsideUnit(values[2])))
                values = null;
        }
        else if (name == "steps")
        {
            int? count = CssGrammar.Integer(arguments, minimum: 1);
            if (count is not null)
            {
                values = [CssNumeric.Number(count.Value)];
                if (arguments.TryComma())
                {
                    CssKeyword? position = CssGrammar.Keyword(
                        arguments,
                        "jump-start",
                        "jump-end",
                        "jump-none",
                        "jump-both",
                        "start",
                        "end"
                    );
                    if (position is null || (position.Name == "jump-none" && count < 2))
                        values = null;
                    else
                        values.Add(position);
                }
                if (!arguments.AtEnd)
                    values = null;
            }
        }
        else if (name == "linear")
            values = LinearStops(arguments);
        if (values is null)
            return null;
        reader.Next();
        return new CssFunctionValue(name, values);
    }

    // The points of linear(), each with where it stands (CSS Easing 2 §2.2): an output of two places is two points, and one
    // of none is placed between those around it.
    private static List<CssValue>? LinearStops(CssValueReader reader)
    {
        var points = new List<(double Output, double? At)>();
        do
        {
            var parts = new List<CssNumericLiteral>(3);
            while (parts.Count < 3 && CssGrammar.Numeric(reader, IsNumberOrPercentage) is CssNumericLiteral part)
                parts.Add(part);
            int output = parts.FindIndex(part => part.Unit == CssUnit.None);
            if (output < 0 || (output == 1 && parts.Count == 3))
                return null;
            double value = parts[output].Value;
            parts.RemoveAt(output);
            if (parts.Exists(part => part.Unit != CssUnit.Percent))
                return null;
            points.Add((value, parts.Count > 0 ? parts[0].Value : null));
            if (parts.Count > 1)
                points.Add((value, parts[1].Value));
        } while (reader.TryComma());
        if (!reader.AtEnd || points.Count < 2)
            return null;
        points[0] = points[0] with { At = points[0].At ?? 0 };
        points[^1] = points[^1] with { At = points[^1].At ?? 100 };
        var values = new List<CssValue>(points.Count);
        double largest = double.NegativeInfinity;
        for (int i = 0; i < points.Count; )
        {
            int next = i;
            while (points[next].At is null)
                next++;
            double from = largest;
            double to = Math.Max(largest, points[next].At!.Value);
            int gaps = next - i + 1;
            for (int k = i; k <= next; k++)
                values.Add(
                    new CssValueList(
                        [
                            CssNumeric.Number(points[k].Output),
                            CssNumeric.Percent(k == next ? to : from + (to - from) * (k - i + 1) / gaps),
                        ],
                        CssSeparator.Space
                    )
                );
            largest = to;
            i = next + 1;
        }
        return values;
    }

    // none | [ all | <custom-ident> ]#
    internal static CssValue? TransitionProperty(CssValueReader reader) =>
        reader.TryKeyword("none")
            ? CssKeyword.None
            : CommaList(r =>
                r.TryKeyword("all") ? CssKeyword.Of("all")
                : r.Peek is CssToken { Kind: CssTokenKind.Ident } ident
                && !IsKeyword(ident.Value, "none")
                && CssGrammar.CustomIdent(r) is { } name
                    ? new CssCustomIdent(name.StartsWith("--", StringComparison.Ordinal) ? name : CssValueReader.Lower(name))
                : null
            )(reader);

    private static bool IsNumberOrPercentage(CssNumericKind kind) => kind is CssNumericKind.Number or CssNumericKind.Percentage;

    private static bool IsKeyword(string text, string keyword) => text.Equals(keyword, StringComparison.OrdinalIgnoreCase);

    private static bool OutsideUnit(CssValue value) => value is CssNumericLiteral { Value: < 0 or > 1 };

    internal static readonly Func<CssValueReader, CssValue?> AnimationName = r =>
        r.TryKeyword("none") ? CssKeyword.None
        : CssGrammar.String(r) is { } text ? new CssCustomIdent(text.Text)
        : CssGrammar.CustomIdent(r) is { } name ? new CssCustomIdent(name)
        : null;

    internal static readonly Func<CssValueReader, CssValue?> AnimationDuration = Or(
        Keywords("auto"),
        r => CssGrammar.Time(r, nonNegative: true)
    );

    internal static readonly Func<CssValueReader, CssValue?> AnimationDelay = r => CssGrammar.Time(r);

    internal static readonly Func<CssValueReader, CssValue?> IterationCount = Or(Keywords("infinite"), NonNegativeNumber);

    internal static readonly Func<CssValueReader, CssValue?> AnimationDirection = Keywords(
        "normal reverse alternate alternate-reverse"
    );

    internal static readonly Func<CssValueReader, CssValue?> FillMode = Keywords("none forwards backwards both");

    internal static readonly Func<CssValueReader, CssValue?> PlayState = Keywords("running paused");

    // normal | [light | dark | <custom-ident>]+ && only?
    internal static CssValue? ColorScheme(CssValueReader reader)
    {
        if (reader.TryKeyword("normal"))
            return CssKeyword.Normal;
        bool only = reader.TryKeyword("only");
        var schemes = new List<CssValue>();
        while (CssGrammar.CustomIdent(reader, "normal", "only", "none") is { } name)
        {
            // Only light and dark mean anything; other names are kept as written, never interned.
            string lower = CssValueReader.Lower(name);
            schemes.Add(lower is "light" or "dark" ? CssKeyword.Of(lower) : new CssCustomIdent(name));
        }
        if (schemes.Count == 0)
            return null;
        if (!only)
            only = reader.TryKeyword("only");
        if (only)
            schemes.Add(CssKeyword.Of("only"));
        return new CssValueList(schemes, CssSeparator.Space);
    }
}
