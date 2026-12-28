using Darkraise.Css;
using Darkraise.Css.Values;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web;

// The svg elements a page's drawings name by id, in whichever inline svg they stand; read once for a paint.
internal sealed class SvgTargets(StyleEngine styles)
{
    private const int ElementsPerStep = 16;

    private static readonly CssProperty Display = CssProperties.Find("display")!;

    private Dictionary<string, HtmlElement>? _elements;

    internal void Forget() => _elements = null;

    // The first element of the page with an id, when it is an svg one.
    internal HtmlElement? Find(HtmlDocument? document, string id)
    {
        if (_elements is null)
        {
            _elements = new Dictionary<string, HtmlElement>(StringComparer.Ordinal);
            int count = 0;
            foreach (HtmlElement element in document?.DescendantElements() ?? [])
            {
                if (++count % ElementsPerStep == 0)
                    styles.Meter?.Step(1);
                if (element.Id is { Length: > 0 } name)
                    _elements.TryAdd(name, element);
            }
        }
        return _elements.TryGetValue(id, out HtmlElement? found) && found.IsSvg ? found : null;
    }

    // As in Chrome, a gradient or clip path in what display: none hides paints nothing.
    internal bool IsHidden(HtmlElement element)
    {
        for (HtmlElement? at = element; at is not null; at = at.ParentElement)
        {
            styles.Meter?.Step(1);
            if (at.LocalName != "symbol" && styles.GetComputedStyle(at).Get(Display) is CssKeyword { Name: "none" })
                return true;
        }
        return false;
    }
}
