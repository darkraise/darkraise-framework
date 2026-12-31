using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// The members that give scripts the attributes of old HTML (HTML §16.3).
internal sealed partial class DomBindings
{
    // One tag of each prototype, and the members that are the text of an attribute.
    private static readonly (string Tag, string[] Members)[] OldTexts =
    [
        ("br", ["clear"]),
        ("caption", ["align"]),
        ("col", ["align", "vAlign", "width"]),
        ("div", ["align"]),
        ("embed", ["align"]),
        ("font", ["face", "size"]),
        ("h1", ["align"]),
        ("hr", ["align", "color", "size", "width"]),
        ("img", ["align"]),
        ("legend", ["align"]),
        ("li", ["type"]),
        ("object", ["align", "type"]),
        ("p", ["align"]),
        ("table", ["align", "border", "frame", "rules", "summary", "width"]),
        ("tbody", ["align", "vAlign"]),
        ("td", ["align", "axis", "height", "width", "vAlign", "abbr"]),
        ("tr", ["align", "vAlign"]),
        ("ul", ["type"]),
    ];

    // Those that null leaves empty.
    private static readonly (string Tag, string[] Members)[] OldTextsOfNull =
    [
        ("body", ["text", "link", "vLink", "aLink", "bgColor", "background"]),
        ("font", ["color"]),
        ("img", ["border"]),
        ("table", ["bgColor", "cellPadding", "cellSpacing"]),
        ("td", ["bgColor"]),
        ("tr", ["bgColor"]),
    ];

    private void AddOldAttributes()
    {
        foreach ((string tag, string[] members) in OldTexts)
        foreach (string member in members)
            Reflect(_elementPrototypes[tag], member);
        foreach ((string tag, string[] members) in OldTextsOfNull)
        foreach (string member in members)
            ReflectOldText(_elementPrototypes[tag], member);
        foreach (string tag in new[] { "dl", "menu", "ol", "ul" })
            ReflectBoolean(_elementPrototypes[tag], "compact");
        ReflectBoolean(_elementPrototypes["hr"], "noShade");
        ReflectBoolean(_elementPrototypes["td"], "noWrap");
        foreach (string member in new[] { "hspace", "vspace" })
            ReflectNumber(_elementPrototypes["img"], member, member, static _ => 0);
    }

    private void ReflectOldText(JsObject p, string name)
    {
        string key = name.ToLowerInvariant();
        Getter(
            p,
            name,
            (_, self, _) => ElementThis(self).GetAttributeValue(key) ?? "",
            (realm, self, arguments) =>
            {
                JsValue value = Argument(arguments, 0);
                SetAttribute(ElementThis(self), key, value.IsNull ? "" : Text(realm, value));
                return JsValue.Undefined;
            }
        );
    }
}
