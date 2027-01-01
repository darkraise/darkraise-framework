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

    private static readonly StyleFlow[] Flows = [default, StyleFlow.RightToLeft];

    // Relative lengths are of the initial font, as in browsers.
    private static readonly CssLengthContext Lengths = new(16, 16, 8, 8, 0, 0);

    // The last value of each property for each kind of page in each layer; which layer goes first is known once all are read.
    private readonly Dictionary<
        (PageKind Pages, PageProperty Property, StyleFlow Flow, CascadeLayer Layer, bool IsImportant),
        PageValue
    > _settings = [];
    private readonly Dictionary<(bool IsFirst, bool IsLeft, StyleFlow Flow, double Width, double Height), PageBox> _boxes = [];

    /// <summary>Whether a rule sets a margin by the direction of the root.</summary>
    internal bool UsesFlow { get; private set; }

    // In the order in which they give way to each other.
    private enum PageKind : byte
    {
        All,
        Left,
        Right,
        First,
    }

    private enum PageProperty : byte
    {
        MarginTop,
        MarginRight,
        MarginBottom,
        MarginLeft,
        Size,
    }

    // A margin or a size; none for one that is given back to the reader.
    private readonly record struct PageValue(
        double? Margin = null,
        bool IsPercent = false,
        (double Width, double Height)? Size = null,
        bool? IsLandscape = null
    );

    /// <summary>Reads a rule; false when it is for pages this module does not tell apart.</summary>
    internal bool Add(CssAtRule rule, CascadeLayer layer)
    {
        if (PagesOf(rule.Prelude) is not { } pages)
            return false;
        _boxes.Clear();
        foreach (CssDeclaration declaration in rule.Declarations)
        {
            string name = declaration.Name.ToLowerInvariant();
            if (name == "size")
            {
                if (ReadSize(declaration.Value) is { } size)
                    Set(PageProperty.Size, new PageValue(Size: size.Size, IsLandscape: size.IsLandscape));
                continue;
            }

            if (!name.StartsWith("margin", StringComparison.Ordinal))
                continue;
            foreach ((CssProperty property, CssValue value) in CssDeclarationParser.Parse(name, declaration.Value).Values)
            {
                PageValue margin =
                    value is not CssNumeric length ? default
                    : length.HasPercent ? new PageValue(length.Resolve(Lengths, 100) / 100, IsPercent: true)
                    : new PageValue(length.Resolve(Lengths, 0));
                foreach (StyleFlow flow in Flows)
                    if (Array.IndexOf(MarginNames, property.In(flow).Name) is >= 0 and var side)
                        SetIn(flow, (PageProperty)side, margin);
                UsesFlow |= property.In(default) != property.In(StyleFlow.RightToLeft);
            }

            void Set(PageProperty property, PageValue value)
            {
                foreach (StyleFlow flow in Flows)
                    SetIn(flow, property, value);
            }

            void SetIn(StyleFlow flow, PageProperty property, PageValue value) =>
                _settings[(pages, property, flow, layer, declaration.Important)] = value;
        }

        return true;
    }

    /// <summary>The box of a page: the rules for its kind go before those for all pages, the first page's before a side's.</summary>
    internal PageBox BoxOf(bool isFirst, bool isLeft, StyleFlow flow, (double Width, double Height) size)
    {
        if (_boxes.TryGetValue((isFirst, isLeft, flow, size.Width, size.Height), out PageBox known))
            return known;
        PageValue sheet = ValueOf(PageProperty.Size);
        (double Width, double Height) used = sheet.Size ?? size;
        if (sheet.Size is null && sheet.IsLandscape is { } wide && wide != used.Width > used.Height)
            used = (used.Height, used.Width);
        var margins = new double?[4];
        for (int side = 0; side < 4; side++)
            if (ValueOf((PageProperty)side) is { Margin: { } margin, IsPercent: var isPercent })
                margins[side] = isPercent ? margin * (side % 2 == 0 ? used.Height : used.Width) : margin;
        var box = new PageBox(sheet.Size is null && sheet.IsLandscape is null ? null : used, sheet.IsLandscape, margins);
        return _boxes[(isFirst, isLeft, flow, size.Width, size.Height)] = box;

        PageValue ValueOf(PageProperty property) =>
            _settings
                .Where(setting =>
                    setting.Key.Property == property
                    && setting.Key.Flow == flow
                    && setting.Key.Pages switch
                    {
                        PageKind.First => isFirst,
                        PageKind.Left => isLeft,
                        PageKind.Right => !isLeft,
                        _ => true,
                    }
                )
                .OrderBy(setting => setting.Key.IsImportant)
                .ThenBy(setting => setting.Key.IsImportant ? -setting.Key.Layer.Rank : setting.Key.Layer.Rank)
                .ThenBy(setting => setting.Key.Pages)
                .Select(setting => setting.Value)
                .LastOrDefault();
    }

    // Null for pages with a name and for more than one pseudo-class.
    private static PageKind? PagesOf(IReadOnlyList<CssComponentValue> prelude)
    {
        CssComponentValue[] parts = [.. prelude.Where(part => part is not CssToken { Kind: CssTokenKind.Whitespace })];
        return parts switch
        {
            [] => PageKind.All,
            [CssToken { Kind: CssTokenKind.Colon }, CssToken { Kind: CssTokenKind.Ident } name] =>
                name.Value.ToLowerInvariant() switch
                {
                    "first" => PageKind.First,
                    "left" => PageKind.Left,
                    "right" => PageKind.Right,
                    _ => null,
                },
            _ => null,
        };
    }

    // <length>{1,2} | auto | [ <page-size> || [ portrait | landscape ] ]
    private static ((double Width, double Height)? Size, bool? IsLandscape)? ReadSize(IReadOnlyList<CssComponentValue> value)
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
