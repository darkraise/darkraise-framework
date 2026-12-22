using Darkraise.Text.Html.Core;

namespace Darkraise.Web;

// An option's selectedness and dirtiness (HTML §4.10.10), which go with the element from one select to another and
// outside any.
internal static class OptionState
{
    private const byte Known = 1;
    private const byte Selected = 2;
    private const byte Dirty = 4;

    // Until something else sets it, it is what the selected attribute says.
    internal static bool IsSelected(HtmlElement option) =>
        (option.RuntimeFlags & Known) != 0 ? (option.RuntimeFlags & Selected) != 0 : option.HasAttribute("selected");

    internal static void Set(HtmlElement option, bool selected) =>
        option.RuntimeFlags = (byte)(option.RuntimeFlags & Dirty | Known | (selected ? Selected : 0));

    // A script or the user chose: the attribute no longer matters.
    internal static bool IsDirty(HtmlElement option) => (option.RuntimeFlags & Dirty) != 0;

    internal static void MarkDirty(HtmlElement option) => option.RuntimeFlags |= Dirty;

    internal static void Clear(HtmlElement option) => option.RuntimeFlags = 0;

    // The select an option or an option group is in, itself for a select.
    internal static HtmlElement? SelectOf(HtmlElement element) =>
        element switch
        {
            { LocalName: "select" } => element,
            { LocalName: "optgroup" or "option", ParentElement: { LocalName: "select" } select } => select,
            { LocalName: "option", ParentElement: { LocalName: "optgroup", ParentElement: { LocalName: "select" } select } } =>
                select,
            _ => null,
        };

    // The options of a select, or of an option group, in order.
    internal static IEnumerable<HtmlElement> OptionsOf(HtmlElement list)
    {
        foreach (HtmlElement child in list.Children)
            if (child.LocalName == "option")
                yield return child;
            else if (child.LocalName == "optgroup" && list.LocalName == "select")
                foreach (HtmlElement option in child.Children)
                    if (option.LocalName == "option")
                        yield return option;
    }
}
