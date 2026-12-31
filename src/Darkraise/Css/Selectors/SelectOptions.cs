using Darkraise.Text.Html.Core;

namespace Darkraise.Css.Selectors;

// Which options a select has (HTML §4.10.7): those of its groups and of any other element in it, however deep, but none
// inside another option, a datalist, a nested select or a group within a group.
internal static class SelectOptions
{
    // The select whose option or group the element is or could hold, itself for a select.
    internal static HtmlElement? SelectOf(HtmlElement element)
    {
        bool grouped = false;
        for (HtmlElement? at = element; at is not null; at = at.ParentElement)
        {
            switch (at.LocalName)
            {
                case "select":
                    return at;
                case "optgroup" when !grouped:
                    grouped = true;
                    break;
                case "option" when at == element:
                    break;
                case "option" or "optgroup" or "datalist" or "hr":
                    return null;
            }
        }
        return null;
    }

    // The group an option of a select is in.
    internal static HtmlElement? GroupOf(HtmlElement option)
    {
        for (HtmlElement? at = option.ParentElement; at is not null; at = at.ParentElement)
        {
            if (at.LocalName == "optgroup")
                return at;
            if (at.LocalName is "select" or "option" or "datalist")
                return null;
        }
        return null;
    }

    // The element after `at` (null: the first) among the options and groups of a select, of a group or of another element
    // in one, with the elements that only hold some, so that a caller can count every step.
    internal static HtmlElement? Next(HtmlElement list, HtmlElement? at)
    {
        HtmlElement? child =
            at is null
            || at.LocalName switch
            {
                "option" or "select" or "datalist" or "hr" => false,
                "optgroup" => list.LocalName != "optgroup" && GroupOf(at) is null,
                _ => true,
            }
                ? (at ?? list).FirstElementChild
                : null;
        if (child is not null)
            return child;
        for (; at is not null && at != list; at = at.ParentElement)
            if (at.NextElementSibling is { } next)
                return next;
        return null;
    }
}
