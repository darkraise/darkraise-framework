using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

// The radio buttons of a tree by their group (HTML §4.10.5.1.17): those of one name and one form owner, in document order.
// One walk finds them all, so that asking for every button's group costs no more than one.
internal sealed class RadioGroups
{
    private static readonly IReadOnlyList<HtmlElement> None = [];

    private readonly Dictionary<HtmlElement, List<HtmlElement>> _groups = new(ReferenceEqualityComparer.Instance);

    internal RadioGroups(HtmlNode root)
    {
        Root = root;
        List<HtmlElement> radios = [.. DomBindings.Elements(root).Where(IsGrouped)];
        // A form attribute names a form of the document only (HTML §4.10.17.3).
        Dictionary<string, HtmlElement>? named = null;
        if (root is HtmlDocument && radios.Exists(radio => radio.HasAttribute("form")))
        {
            named = new(StringComparer.Ordinal);
            foreach (HtmlElement element in DomBindings.Elements(root))
                if (element.GetAttributeValue("id") is { } id)
                    named.TryAdd(id, element);
        }
        var around = new Dictionary<HtmlElement, HtmlElement?>(ReferenceEqualityComparer.Instance);
        var groups = new Dictionary<(string Name, HtmlElement? Form), List<HtmlElement>>();
        foreach (HtmlElement radio in radios)
        {
            HtmlElement? form =
                named is not null && radio.GetAttributeValue("form") is { } id
                    ? named.GetValueOrDefault(id) is { LocalName: "form" } owner
                        ? owner
                        : null
                    : FormAround(radio, around);
            (string, HtmlElement?) key = (radio.GetAttributeValue("name")!, form);
            if (!groups.TryGetValue(key, out List<HtmlElement>? group))
                groups[key] = group = [];
            group.Add(radio);
            _groups[radio] = group;
        }
    }

    internal HtmlNode Root { get; }

    // A radio button without a name is in no group.
    internal static bool IsGrouped(HtmlElement element) =>
        element.LocalName == "input"
        && element.GetAttributeValue("type")?.Equals("radio", StringComparison.OrdinalIgnoreCase) == true
        && element.GetAttributeValue("name") is { Length: > 0 };

    // The radio buttons of an element's group, itself included: one list for all of them. Empty for any other element.
    internal IReadOnlyList<HtmlElement> Of(HtmlElement element) => _groups.GetValueOrDefault(element) ?? None;

    // Each ancestor is passed once, whatever the number of radio buttons under it.
    private static HtmlElement? FormAround(HtmlElement radio, Dictionary<HtmlElement, HtmlElement?> around)
    {
        var passed = new List<HtmlElement>();
        HtmlElement? form = null;
        for (HtmlElement? e = radio.ParentElement; e is not null; e = e.ParentElement)
        {
            if (around.TryGetValue(e, out form))
                break;
            passed.Add(e);
            if (e.LocalName == "form")
            {
                form = e;
                break;
            }
        }
        foreach (HtmlElement e in passed)
            around[e] = form;
        return form;
    }
}
