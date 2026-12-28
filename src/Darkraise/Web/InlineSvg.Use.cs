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
    private static readonly HashSet<string> UsePlacing = ["x", "y", "width", "height", "href", "xlink:href"];

    // Inside a copy, the style of what is around the element being written.
    private ComputedStyle? _around;

    // Whether what is written stands elsewhere in the page, so that its ids are not this document's and it counts as copied.
    private bool _isCopy;

    // What moves the shapes written straight into a clip path, which holds no groups; null elsewhere.
    private Matrix3x2? _clip;

    private ComputedStyle StyleOf(HtmlElement element) =>
        _around is { } around ? _styles.StyleOfCopy(element, around) : _styles.GetComputedStyle(element);

    // What a use element inside a clip path may name (CSS Masking §6.1).
    private static readonly HashSet<string> ClipShapes =
    [
        "path",
        "rect",
        "circle",
        "ellipse",
        "line",
        "polygon",
        "polyline",
        "text",
    ];

    // Where the outermost copy being written starts.
    private int _copyStart;

    // The elements being copied, each inside the one before.
    private readonly List<HtmlElement> _copied = [];

    // The ids of this document, and those its paints and clips name.
    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
    private readonly List<string> _named = [];

    private void WriteUse(HtmlElement use, ComputedStyle style, Vector2 view, string[] handed, int depth)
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
        (float x, float y) = (Place("x", view.X), Place("y", view.Y));
        if (_clip is { } clip)
        {
            if (!ClipShapes.Contains(target.LocalName) || style.Get(Display) is CssKeyword { Name: "none" })
                return;
            _clip = Matrix3x2.CreateTranslation(x, y) * MatrixOf(use, style, view) * clip;
            WriteCopy(target, use, style, view, handed, depth);
            _clip = clip;
            return;
        }
        _builder.Append("<g");
        string[] own = WriteAttributes(use, style, view, handed);
        _builder.Append('>');
        bool moved = (x, y) != (0, 0);
        if (moved)
        {
            _builder.Append("<g");
            Attribute("transform", $"translate({Number(x)} {Number(y)})");
            _builder.Append('>');
        }
        WriteCopy(target, use, style, view, own, depth);
        _builder.Append(moved ? "</g></g>" : "</g>");

        float Place(string name, float whole) =>
            SvgGeometry.TryLength(style, "use", CssProperties.Find(name)!, view, out float? length)
                ? length ?? 0
                : SvgReader.Length(use.GetAttributeValue(name), whole, style.FontSize) ?? 0;
    }

    private void WriteCopy(HtmlElement target, HtmlElement use, ComputedStyle style, Vector2 view, string[] handed, int depth)
    {
        ComputedStyle? around = _around;
        bool wasCopy = BeginCopy(target);
        _around = style;
        WriteElement(target, view, handed, depth + 1, use);
        _around = around;
        EndCopy(wasCopy);
    }

    private bool BeginCopy(HtmlElement target)
    {
        bool wasCopy = _isCopy;
        if (!wasCopy)
            _copyStart = _builder.Length;
        _isCopy = true;
        _copied.Add(target);
        return wasCopy;
    }

    private void EndCopy(bool wasCopy)
    {
        _copied.RemoveAt(_copied.Count - 1);
        _isCopy = wasCopy;
        if (!wasCopy)
            _targets.AddCopied(_builder.Length - _copyStart);
    }

    private bool IsPastCopies()
    {
        if (!_isCopy || _targets.TakeCopy(_builder.Length - _copyStart))
            return false;
        Report("The copies of SVG use elements, markers and patterns of the page draw too much: the rest is not shown.");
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
    private Vector2 SizeOf(HtmlElement symbol, ComputedStyle style, HtmlElement use, Vector2 view)
    {
        float Length(string name, float whole) =>
            SvgReader.Length(use.GetAttributeValue(name), whole, _around!.FontSize)
            ?? SvgReader.Length(symbol.GetAttributeValue(name), whole, style.FontSize)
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
