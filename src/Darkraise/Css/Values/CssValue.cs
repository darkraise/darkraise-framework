namespace Darkraise.Css.Values;

/// <summary>
/// A declared value as the grammar of its property reads it: specified values, before the cascade resolves relative
/// units, percentages, <c>currentColor</c> and the CSS-wide keywords.
/// </summary>
internal abstract class CssValue
{
    private protected CssValue() { }
}

/// <summary>An identifier keyword, ASCII-lowercased.</summary>
internal sealed class CssKeyword : CssValue
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, CssKeyword> Interned = new(
        StringComparer.Ordinal
    );

    internal static readonly CssKeyword Auto = Of("auto");
    internal static readonly CssKeyword None = Of("none");
    internal static readonly CssKeyword Normal = Of("normal");
    internal static readonly CssKeyword Initial = Of("initial");

    private CssKeyword(string name) => Name = name;

    internal string Name { get; }

    // The keywords every property accepts as its whole value.
    internal bool IsCssWide => Name is "inherit" or "initial" or "unset" or "revert" or "revert-layer";

    internal static CssKeyword Of(string lowercaseName) => Interned.GetOrAdd(lowercaseName, static n => new CssKeyword(n));

    public override string ToString() => Name;
}

internal sealed class CssString(string text) : CssValue
{
    internal string Text { get; } = text;

    public override string ToString() => $"\"{Text}\"";
}

/// <param name="address">The address as the sheet writes it.</param>
/// <param name="sheet">The file of the sheet the address is relative to; null for the document itself.</param>
internal sealed class CssUrl(string address, string? sheet = null) : CssValue
{
    internal string Address { get; } = address;

    internal string? Sheet { get; } = sheet;

    // The image-set() of a computed value it was chosen from, and how many of its pixels are one CSS pixel.
    internal CssImageSet? Set { get; init; }

    internal double Density { get; init; } = 1;

    // A value read from a sheet's file, its addresses relative to that file.
    internal static CssValue From(string sheet, CssValue value) =>
        value switch
        {
            CssUrl { Sheet: null } url => new CssUrl(url.Address, sheet),
            CssValueList list when list.Items.Any(item => item is CssUrl or CssImageSet or CssValueList) => new CssValueList(
                [.. list.Items.Select(item => From(sheet, item))],
                list.Separator
            ),
            CssImageSet set => set.With(image => From(sheet, image)),
            _ => value,
        };

    public override string ToString() => $"url({Address})";
}

internal enum CssSeparator : byte
{
    Space,
    Comma,
    Slash,
}

/// <summary>Values written one after another: the layers of a background, the families of a font, the terms of a track list.</summary>
internal sealed class CssValueList(IReadOnlyList<CssValue> items, CssSeparator separator) : CssValue
{
    internal IReadOnlyList<CssValue> Items { get; } = items;

    internal CssSeparator Separator { get; } = separator;

    public override string ToString() =>
        string.Join(
            Separator switch
            {
                CssSeparator.Comma => ", ",
                CssSeparator.Slash => " / ",
                _ => " ",
            },
            Items
        );
}

/// <summary>
/// A function whose arguments the grammar has checked and typed: a transform function, <c>repeat()</c>,
/// <c>minmax()</c>, <c>fit-content()</c>, <c>cubic-bezier()</c>, <c>steps()</c>, <c>inset()</c>, <c>rect()</c>,
/// <c>local()</c>, <c>format()</c>.
/// </summary>
internal sealed class CssFunctionValue(string name, IReadOnlyList<CssValue> arguments) : CssValue
{
    internal string Name { get; } = name;

    internal IReadOnlyList<CssValue> Arguments { get; } = arguments;

    public override string ToString() => $"{Name}({string.Join(", ", Arguments)})";
}

/// <summary>A grid's line names in brackets, <c>[header-start main]</c>.</summary>
internal sealed class CssLineNames(IReadOnlyList<string> names) : CssValue
{
    internal IReadOnlyList<string> Names { get; } = names;

    public override string ToString() => $"[{string.Join(" ", Names)}]";
}

/// <summary>A position (<c>background-position</c>, <c>object-position</c>, <c>at</c> in a gradient) from the top left corner.</summary>
internal sealed class CssPosition(CssNumeric x, CssNumeric y) : CssValue
{
    internal static readonly CssPosition Center = new(CssNumeric.Percent(50), CssNumeric.Percent(50));

    internal CssNumeric X { get; } = x;

    internal CssNumeric Y { get; } = y;

    public override string ToString() => $"{X} {Y}";
}

/// <summary>One shadow of <c>box-shadow</c> or <c>text-shadow</c>; a missing colour is <c>currentColor</c>.</summary>
internal sealed class CssShadow(
    CssNumeric offsetX,
    CssNumeric offsetY,
    CssNumeric blur,
    CssNumeric spread,
    CssColorValue color,
    bool inset
) : CssValue
{
    internal CssNumeric OffsetX { get; } = offsetX;

    internal CssNumeric OffsetY { get; } = offsetY;

    internal CssNumeric Blur { get; } = blur;

    internal CssNumeric Spread { get; } = spread;

    internal CssColorValue Color { get; } = color;

    internal bool Inset { get; } = inset;

    public override string ToString() => $"{(Inset ? "inset " : "")}{OffsetX} {OffsetY} {Blur} {Spread} {Color}";
}

/// <summary><c>grid-template-areas</c>: the named cell of each row and column, null for a <c>.</c> cell.</summary>
internal sealed class CssGridAreas(IReadOnlyList<IReadOnlyList<string?>> rows) : CssValue
{
    internal IReadOnlyList<IReadOnlyList<string?>> Rows { get; } = rows;

    internal int ColumnCount => Rows[0].Count;

    public override string ToString() =>
        string.Join(" ", Rows.Select(row => $"\"{string.Join(" ", row.Select(cell => cell ?? "."))}\""));
}

/// <summary>A name the author chose (a grid line or area, an animation, a counter style), with its case kept.</summary>
internal sealed class CssCustomIdent(string name) : CssValue
{
    internal string Name { get; } = name;

    public override string ToString() => Name;
}
