using Darkraise.Css.Syntax;
using Darkraise.Css.Values;

namespace Darkraise.Css.Cascade;

/// <summary>The size and the margins of a page in CSS pixels, null where no rule says; top, right, bottom, left.</summary>
internal readonly record struct PageBox((double Width, double Height)? Size, bool? IsLandscape, double?[] Margins)
{
    internal static PageBox None => new(null, null, new double?[4]);
}

/// <summary>
/// The <c>@page</c> rules (CSS Paged Media 3 §5): the first page, the left and the right ones may have margins of their own.
/// Rules for pages with a name, and the boxes in a page's margins, are not read.
/// </summary>
internal sealed class PageRules
{
    private static readonly string[] MarginNames = ["margin-top", "margin-right", "margin-bottom", "margin-left"];

    // Relative lengths are of the initial font, as in browsers.
    private static readonly CssLengthContext Lengths = new(16, 16, 8, 8, 0, 0);

    private readonly List<(CascadeLayer Layer, bool IsImportant, string Pages, Action<PageBoxBuilder> Set)> _settings = [];

    private sealed class PageBoxBuilder
    {
        internal (double, double)? Size;
        internal bool? IsLandscape;
        internal readonly (double Value, bool IsPercent)?[] Margins = new (double, bool)?[4];
    }

    internal bool IsEmpty => _settings.Count == 0;

    /// <summary>Reads a rule; false when it is for pages this module does not tell apart.</summary>
    internal bool Add(CssAtRule rule, CascadeLayer layer)
    {
        string? pages = PagesOf(rule.Prelude);
        if (pages is null)
            return false;
        foreach (CssDeclaration declaration in rule.Declarations)
        {
            string name = declaration.Name.ToLowerInvariant();
            if (name == "size")
            {
                if (ReadSize(declaration.Value) is { } size)
                    Set(box => (box.Size, box.IsLandscape) = size);
                continue;
            }

            if (!name.StartsWith("margin", StringComparison.Ordinal))
                continue;
            foreach ((CssProperty property, CssValue value) in CssDeclarationParser.Parse(name, declaration.Value).Values)
            {
                int side = Array.IndexOf(MarginNames, property.Name);
                if (side < 0)
                    continue;
                if (value is CssNumeric length)
                {
                    (double, bool) margin = length.HasPercent
                        ? (length.Resolve(Lengths, 100) / 100, true)
                        : (length.Resolve(Lengths, 0), false);
                    Set(box => box.Margins[side] = margin);
                }
                else
                    Set(box => box.Margins[side] = null);
            }

            void Set(Action<PageBoxBuilder> set) => _settings.Add((layer, declaration.Important, pages, set));
        }

        return true;
    }

    /// <summary>The box of a page: the rules for its kind go before those for all pages, the first page's before a side's.</summary>
    internal PageBox BoxOf(bool isFirst, bool isLeft, (double Width, double Height) size)
    {
        var box = new PageBoxBuilder();
        foreach (
            (_, _, _, Action<PageBoxBuilder> set) in _settings
                .Where(setting =>
                    setting.Pages switch
                    {
                        "" => true,
                        ":first" => isFirst,
                        ":left" => isLeft,
                        ":right" => !isLeft,
                        _ => false,
                    }
                )
                .OrderBy(setting => setting.IsImportant)
                .ThenBy(setting => setting.IsImportant ? -setting.Layer.Rank : setting.Layer.Rank)
                .ThenBy(setting =>
                    setting.Pages switch
                    {
                        "" => 0,
                        ":first" => 2,
                        _ => 1,
                    }
                )
        )
            set(box);
        (double Width, double Height) used = box.Size ?? size;
        if (box.Size is null && box.IsLandscape is { } wide && wide != used.Width > used.Height)
            used = (used.Height, used.Width);
        var margins = new double?[4];
        for (int side = 0; side < 4; side++)
            if (box.Margins[side] is { } margin)
                margins[side] = margin.IsPercent ? margin.Value * (side % 2 == 0 ? used.Height : used.Width) : margin.Value;
        return new PageBox(box.Size is null && box.IsLandscape is null ? null : used, box.IsLandscape, margins);
    }

    // The empty text, or the one pseudo-class; null for a name or more than one.
    private static string? PagesOf(IReadOnlyList<CssComponentValue> prelude)
    {
        CssComponentValue[] parts = [.. prelude.Where(part => part is not CssToken { Kind: CssTokenKind.Whitespace })];
        return parts switch
        {
            [] => "",
            [CssToken { Kind: CssTokenKind.Colon }, CssToken { Kind: CssTokenKind.Ident } name]
                when name.Value.ToLowerInvariant() is "first" or "left" or "right" => ":" + name.Value.ToLowerInvariant(),
            _ => null,
        };
    }

    // <length>{1,2} | auto | [ <page-size> || [ portrait | landscape ] ]
    private static ((double, double)?, bool?)? ReadSize(IReadOnlyList<CssComponentValue> value)
    {
        var reader = new CssValueReader(value);
        if (CssPropertyGrammars.NonNegativeLength(reader) is CssNumeric width)
        {
            double across = width.Resolve(Lengths, 0),
                down = reader.AtEnd ? across
                : CssPropertyGrammars.NonNegativeLength(reader) is CssNumeric height ? height.Resolve(Lengths, 0)
                : 0;
            return reader.AtEnd && across > 0 && down > 0 ? ((across, down), null) : null;
        }

        (double Width, double Height)? size = null;
        bool? isLandscape = null;
        if (reader.TryKeyword("auto"))
            return reader.AtEnd ? (null, null) : null;
        while (!reader.AtEnd)
        {
            string? word = reader.PeekKeyword();
            if (word is null)
                return null;
            reader.Next();
            if (word is "portrait" or "landscape" && isLandscape is null)
                isLandscape = word == "landscape";
            else if (size is null && NamedSize(word) is { } named)
                size = named;
            else
                return null;
        }

        if (size is { } paper && isLandscape == true)
            size = (paper.Height, paper.Width);
        return size is null && isLandscape is null ? null : (size, isLandscape);
    }

    private static (double Width, double Height)? NamedSize(string name)
    {
        const double mm = 96 / 25.4,
            inch = 96;
        return name switch
        {
            "a5" => (148 * mm, 210 * mm),
            "a4" => (210 * mm, 297 * mm),
            "a3" => (297 * mm, 420 * mm),
            "b5" => (176 * mm, 250 * mm),
            "b4" => (250 * mm, 353 * mm),
            "jis-b5" => (182 * mm, 257 * mm),
            "jis-b4" => (257 * mm, 364 * mm),
            "letter" => (8.5 * inch, 11 * inch),
            "legal" => (8.5 * inch, 14 * inch),
            "ledger" => (11 * inch, 17 * inch),
            _ => null,
        };
    }
}
