using Darkraise.Css.Selectors;
using Darkraise.Scripting.Runtime;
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

    // The options of a select, or of what holds some in one, in order.
    internal static IEnumerable<HtmlElement> OptionsOf(HtmlElement list)
    {
        for (HtmlElement? at = SelectOptions.Next(list, null); at is not null; at = SelectOptions.Next(list, at))
            if (at.LocalName == "option")
                yield return at;
            else
                Heap.Step();
    }
}
