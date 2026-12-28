using System.Numerics;
using Darkraise.Css;
using Darkraise.Css.Values;
using Darkraise.Imaging.Svg;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web;

// A use element (SVG 2 §5.6) as a group holding a copy of what it names, wherever in the page that stands: the rasterizer
// knows no symbol, sees one svg only, and would give the copy the paint of the place it was copied from.
internal sealed partial class InlineSvg
{
    private static readonly CssProperty Color = CssProperties.Find("color")!;

    // What a copy inherits from its use element, unless a rule or an attribute of its own sets it.
    private static readonly CssProperty[] Inherited =
    [
        Color,
        Fill,
        Stroke,
        CssProperties.Find("stroke-width")!,
        .. Handed,
        Visibility,
    ];

    private static readonly HashSet<string> UsePlacing = ["x", "y", "width", "height", "href", "xlink:href"];

    private sealed record Inheritance(CssValue[] Values, CssColor Color);

    // Inside a copy, what the element being written has and what the element around it has.
    private Inheritance? _has;
    private Inheritance? _around;

    // Copies of copies multiply: the most elements one svg draws through use elements.
    private const int MostCopied = 100_000;
    private int _written;

    // The elements being copied, each inside the one before.
    private readonly List<HtmlElement> _copied = [];

    // The ids of this document, and those its paints and clips name.
    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
    private readonly List<string> _named = [];

    private CssValue ValueOf(ComputedStyle style, CssProperty property) =>
        _has is { } has && Array.IndexOf(Inherited, property) is >= 0 and int i ? has.Values[i] : style.Get(property);

    private CssColor ColorOf(ComputedStyle style, CssValue value)
    {
        if (_has is not { } has || value is not CssColorValue color)
            return style.ResolveColor(value);
        style.Step(color.Size);
        return color.Resolve(has.Color, style.UsesDarkScheme);
    }

    private static Inheritance InheritanceOf(ComputedStyle style) =>
        new([.. Inherited.Select(style.Get)], style.ResolveColor(null));

    private static Inheritance Inherit(ComputedStyle style, Inheritance around)
    {
        if (!Inherited.Any(style.IsDeclared))
            return around;
        return new Inheritance(
            [.. Inherited.Select((property, i) => style.IsDeclared(property) ? style.Get(property) : around.Values[i])],
            style.IsDeclared(Color) ? style.ResolveColor(null) : around.Color
        );
    }

    private void WriteUse(HtmlElement use, Vector2 view, string[] handed, int depth)
    {
        string address = (use.GetAttributeValue("href") ?? use.GetAttributeValue("xlink:href") ?? "").Trim();
        if (!address.StartsWith('#'))
        {
            if (address.Length > 0)
                Report("An SVG use element that names another file is not shown.");
            return;
        }
        if (_targets.Find(_root.OwnerDocument, address[1..]) is not { } target || _copied.Contains(target) || Holds(target, use))
            return;
        ComputedStyle style = _styles.GetComputedStyle(use);
        _builder.Append("<g");
        string[] own = WriteAttributes(use, view, handed);
        (float x, float y) = (Place("x", view.X), Place("y", view.Y));
        _builder.Append('>');
        bool moved = (x, y) != (0, 0);
        if (moved)
        {
            _builder.Append("<g");
            Attribute("transform", $"translate({Number(x)} {Number(y)})");
            _builder.Append('>');
        }
        (Inheritance? has, Inheritance? around) = (_has, _around);
        _around = _has ??= InheritanceOf(style);
        _copied.Add(target);
        WriteElement(target, view, own, depth + 1, use);
        _copied.RemoveAt(_copied.Count - 1);
        (_has, _around) = (has, around);
        _builder.Append(moved ? "</g></g>" : "</g>");

        float Place(string name, float whole) =>
            SvgGeometry.TryLength(style, "use", CssProperties.Find(name)!, view, out float? length)
                ? length ?? 0
                : SvgReader.Length(use.GetAttributeValue(name), whole, style.FontSize) ?? 0;
    }

    private bool IsPastCopies()
    {
        if (_has is null || ++_written <= MostCopied)
            return false;
        Report("An SVG draws more than 100,000 elements through use elements: the rest are not shown.");
        return true;
    }

    private bool Holds(HtmlElement target, HtmlElement use)
    {
        for (HtmlElement? at = use; at is not null; at = at.ParentElement)
        {
            _styles.Meter?.Step(1);
            if (at == target)
                return true;
        }
        return false;
    }

    // The size a use element gives the symbol or svg it names, else what that has of its own.
    private Vector2 SizeOf(HtmlElement symbol, HtmlElement use, Vector2 view)
    {
        float Length(string name, float whole) =>
            SvgReader.Length(use.GetAttributeValue(name), whole, _styles.GetComputedStyle(use).FontSize)
            ?? SvgReader.Length(symbol.GetAttributeValue(name), whole, _styles.GetComputedStyle(symbol).FontSize)
            ?? whole;
        return new Vector2(Length("width", view.X), Length("height", view.Y));
    }

    private void Name(string address)
    {
        if (address.Length > 1 && address[0] == '#')
            _named.Add(address[1..]);
    }

    // The gradients and clip paths the drawing names that stand in another svg of the page or in a symbol.
    private void WriteNamed(Vector2 view, string[] handed)
    {
        bool open = false;
        for (int i = 0; i < _named.Count && _builder.Length <= SvgDocument.MaxBytes; i++)
        {
            if (
                !_ids.Add(_named[i])
                || _targets.Find(_root.OwnerDocument, _named[i])
                    is not { LocalName: "lineargradient" or "radialgradient" or "clippath" } target
                || _targets.IsHidden(target)
            )
                continue;
            if (!open)
                _builder.Append("<defs>");
            open = true;
            WriteElement(target, view, handed, depth: 1);
        }
        if (open)
            _builder.Append("</defs>");
    }
}
