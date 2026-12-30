using System.Numerics;
using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Values;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web;

// A mask (CSS Masking §7) of plain white shapes, as drawing programs write them, is a clip path of the same shapes. The
// rasterizer knows no other: what those hide is shown, and reported.
internal sealed partial class InlineSvg
{
    private static readonly CssProperty MaskImage = CssProperties.Find("mask-image")!;

    // Whether the element that is written next has its mask around it.
    private bool _isMasked;

    private int _masks;

    private readonly Dictionary<HtmlElement, bool> _clips = [];

    private HtmlElement? MaskOf(HtmlElement element, ComputedStyle style)
    {
        if (_clip is not null)
            return null;
        string address;
        if (style.Get(MaskImage) is CssValueList { Items: [CssUrl url] })
            address = url.Address;
        else if (element.GetAttributeValue("mask")?.Trim() is ['u', 'r', 'l', '(', .. var inside, ')'])
            address = inside.Trim().Trim('"', '\'');
        else
            return null;
        return
            address.Trim() is ['#', .. var id]
            && _targets.Find(_root.OwnerDocument, id) is { LocalName: "mask" } mask
            && !_copied.Contains(mask)
            ? mask
            : null;
    }

    // Opens a group the mask cuts; false, and nothing written, for a mask that is no clip.
    private bool OpenMask(HtmlElement mask, HtmlElement element, ComputedStyle style, Vector2 view, string[] handed, int depth)
    {
        if (!_clips.TryGetValue(mask, out bool isClip))
            _clips[mask] = isClip = IsClip(mask);
        if (!isClip)
        {
            Report("An SVG mask of more than plain white shapes is not applied.");
            return false;
        }
        string id = $"darkraise-mask-{_masks++}";
        _builder.Append("<clipPath");
        Attribute("id", id);
        _builder.Append('>');
        (ComputedStyle? around, MarkedShape? marked) = (_around, _marked);
        bool wasCopy = BeginCopy(mask);
        // The clip is around the element, so that the element's own place has yet to move it.
        _clip = MatrixOf(element, style, view);
        (_around, _marked) = (null, null);
        _cutsFill = true;
        WriteChildren(mask, view, handed, depth + 1);
        (_clip, _cutsFill) = (null, false);
        (_around, _marked) = (around, marked);
        EndCopy(wasCopy);
        _builder.Append("</clipPath><g");
        Attribute("clip-path", $"url(#{id})");
        _builder.Append('>');
        return true;
    }

    private bool IsClip(HtmlElement mask)
    {
        if (mask.GetAttributeValue("maskContentUnits") == "objectBoundingBox")
            return false;
        foreach (HtmlElement shape in mask.Children)
        {
            _styles.Meter?.Step(1);
            if (shape.LocalName is "title" or "desc")
                continue;
            ComputedStyle style = _styles.GetComputedStyle(shape);
            if (
                !ClipShapes.Contains(shape.LocalName)
                || shape.LocalName == "text"
                || shape.GetAttributeValue("mask") is not null
                || style.Get(Fill) is not CssColorValue fill
                || style.ResolveColor(fill).ToBytes() is not { R: 255, G: 255, B: 255, A: 255 }
                || style.Get(Stroke) is not CssKeyword { Name: "none" }
                || style.Get(ClipPath) is not CssKeyword { Name: "none" }
                || OpacityOf(style, Opacity) < 1
                || OpacityOf(style, FillOpacity) < 1
            )
                return false;
        }
        return true;
    }
}
