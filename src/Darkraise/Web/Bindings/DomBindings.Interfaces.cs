using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// The interfaces that say what an element is, for scripts that ask `instanceof` or extend one, and those of an inline svg.
internal sealed partial class DomBindings
{
    // The interfaces of HTML's elements that have few members of their own or none.
    private static readonly (string Name, string[] Tags)[] PlainInterfaces =
    [
        ("HTMLAreaElement", ["area"]),
        ("HTMLBRElement", ["br"]),
        ("HTMLBodyElement", ["body"]),
        ("HTMLCanvasElement", ["canvas"]),
        ("HTMLDListElement", ["dl"]),
        ("HTMLDataElement", ["data"]),
        ("HTMLDataListElement", ["datalist"]),
        ("HTMLDirectoryElement", ["dir"]),
        ("HTMLDivElement", ["div"]),
        ("HTMLEmbedElement", ["embed"]),
        ("HTMLFontElement", ["font"]),
        ("HTMLHRElement", ["hr"]),
        ("HTMLHeadElement", ["head"]),
        ("HTMLHeadingElement", ["h1", "h2", "h3", "h4", "h5", "h6"]),
        ("HTMLHtmlElement", ["html"]),
        ("HTMLLegendElement", ["legend"]),
        ("HTMLMapElement", ["map"]),
        ("HTMLMenuElement", ["menu"]),
        ("HTMLMetaElement", ["meta"]),
        ("HTMLModElement", ["ins", "del"]),
        ("HTMLObjectElement", ["object"]),
        ("HTMLParagraphElement", ["p"]),
        ("HTMLPictureElement", ["picture"]),
        ("HTMLPreElement", ["pre", "listing", "xmp"]),
        ("HTMLQuoteElement", ["blockquote", "q"]),
        ("HTMLSourceElement", ["source"]),
        ("HTMLSpanElement", ["span"]),
        ("HTMLTableColElement", ["col", "colgroup"]),
        ("HTMLTimeElement", ["time"]),
        ("HTMLTitleElement", ["title"]),
        ("HTMLUListElement", ["ul"]),
    ];

    private static readonly (string Name, string Tag)[] ShapeInterfaces =
    [
        ("SVGSVGElement", "svg"),
        ("SVGGElement", "g"),
        ("SVGPathElement", "path"),
        ("SVGRectElement", "rect"),
        ("SVGCircleElement", "circle"),
        ("SVGEllipseElement", "ellipse"),
        ("SVGLineElement", "line"),
        ("SVGPolylineElement", "polyline"),
        ("SVGPolygonElement", "polygon"),
        ("SVGImageElement", "image"),
        ("SVGTextElement", "text"),
        ("SVGTSpanElement", "tspan"),
        ("SVGUseElement", "use"),
        ("SVGSwitchElement", "switch"),
        ("SVGForeignObjectElement", "foreignobject"),
    ];

    private readonly Dictionary<string, JsObject> _shapePrototypes = new(StringComparer.Ordinal);

    private JsObject SvgElementPrototype { get; }

    private JsObject MathMlElementPrototype { get; }

    private void AddPlainInterfaces()
    {
        foreach ((string name, string[] tags) in PlainInterfaces)
            ElementType(name, tags);
        JsObject media = ElementType("HTMLMediaElement");
        _tagsOf[media] = ["audio", "video"];
        foreach ((string name, string tag) in new[] { ("HTMLAudioElement", "audio"), ("HTMLVideoElement", "video") })
        {
            var p = new JsObject(media);
            Interface(name, p, (JsObject)media.Get("constructor").ObjectOrNull!, null);
            _elementPrototypes[tag] = p;
        }
        AddMedia(media, _elementPrototypes["video"], _elementPrototypes["canvas"]);
        AddEditable();
        JsObject meta = _elementPrototypes["meta"];
        Reflect(meta, "name");
        Reflect(meta, "content");
        Reflect(meta, "httpEquiv", "http-equiv");
        Reflect(meta, "media");
        Reflect(_elementPrototypes["time"], "dateTime", "datetime");
        Reflect(_elementPrototypes["data"], "value");
        Reflect(_elementPrototypes["map"], "name");
        foreach (string name in new[] { "cite", "dateTime" })
            Reflect(_elementPrototypes["ins"], name, name.ToLowerInvariant());
        Reflect(_elementPrototypes["q"], "cite");
        foreach (string name in new[] { "src", "srcset", "sizes", "media", "type" })
            Reflect(_elementPrototypes["source"], name);
        Getter(
            _elementPrototypes["title"],
            "text",
            static (_, self, _) => TextContent(ElementThis(self)),
            static (realm, self, arguments) => SetTextContent(realm, self, arguments)
        );
        // No element here has a shadow tree; libraries ask whether a node is the root of one.
        Interface(
            "ShadowRoot",
            new JsObject(FragmentPrototype),
            (JsObject)FragmentPrototype.Get("constructor").ObjectOrNull!,
            null
        );
    }

    private void AddShapeInterfaces()
    {
        var element = (JsObject)ElementPrototype.Get("constructor").ObjectOrNull!;
        NativeFunction svg = Interface("SVGElement", SvgElementPrototype, element, null);
        Interface("MathMLElement", MathMlElementPrototype, element, null);
        var graphics = new JsObject(SvgElementPrototype);
        NativeFunction shape = Interface("SVGGraphicsElement", graphics, svg, null);
        _tagsOf[graphics] = ShapeTags;
        AddShape(graphics);
        foreach ((string name, string tag) in ShapeInterfaces)
        {
            var p = new JsObject(graphics);
            Interface(name, p, shape, null);
            _shapePrototypes[tag] = p;
        }
    }

    // What SVG's and MathML's elements have as HTML's do (HTML's HTMLOrSVGElement, CSSOM's ElementCSSInlineStyle, the handlers).
    private void ShareElementMembers()
    {
        var keys = new List<PropertyKey>();
        HtmlElementPrototype.CollectOwnKeys(keys);
        foreach (PropertyKey key in keys)
        {
            if (
                key.IsSymbol
                || !(
                    key.Name is "dataset" or "style" or "tabIndex" or "focus" or "blur" or "autofocus" or "nonce"
                    || key.Name.StartsWith("on", StringComparison.Ordinal)
                )
            )
                continue;
            HtmlElementPrototype.TryGetOwnProperty(key, out PropertyDescriptor member);
            foreach (JsObject prototype in new[] { SvgElementPrototype, MathMlElementPrototype })
                if (member.IsAccessor)
                    prototype.AddAccessor(key, member.Getter, member.Setter, member.Flags);
                else
                    prototype.Add(key, member.Value, member.Flags);
        }
    }
}
