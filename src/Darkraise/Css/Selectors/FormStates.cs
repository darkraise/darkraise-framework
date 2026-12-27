using Darkraise.Text.Html.Core;

namespace Darkraise.Css.Selectors;

// The HTML standard's :checked, :disabled and :enabled (§4.16.3) as the markup gives them.
internal static class FormStates
{
    internal static bool CanBeDisabled(HtmlElement element) =>
        element.LocalName is "button" or "input" or "select" or "textarea" or "optgroup" or "option" or "fieldset";

    internal static bool IsDisabled(HtmlElement element) =>
        element.LocalName switch
        {
            "button" or "input" or "select" or "textarea" or "fieldset" => element.HasAttribute("disabled")
                || InDisabledFieldset(element),
            "optgroup" => element.HasAttribute("disabled"),
            "option" => element.HasAttribute("disabled")
                || element.ParentElement is { LocalName: "optgroup" } group && group.HasAttribute("disabled"),
            _ => false,
        };

    // A disabled fieldset disables what it holds, except what is inside its first legend child.
    private static bool InDisabledFieldset(HtmlElement element)
    {
        HtmlElement child = element;
        for (
            HtmlElement? ancestor = element.ParentElement;
            ancestor is not null;
            child = ancestor, ancestor = ancestor.ParentElement
        )
        {
            if (ancestor.LocalName != "fieldset" || !ancestor.HasAttribute("disabled"))
                continue;
            HtmlElement? legend = ancestor.Children.FirstOrDefault(c => c.LocalName == "legend");
            if (legend is null || child != legend)
                return true;
        }
        return false;
    }

    internal static bool IsChecked(HtmlElement element, SelectorContext context)
    {
        bool checkable =
            element.LocalName == "input"
                && element.GetAttributeValue("type") is { } type
                && (
                    type.Equals("checkbox", StringComparison.OrdinalIgnoreCase)
                    || type.Equals("radio", StringComparison.OrdinalIgnoreCase)
                )
            || element.LocalName == "option";
        if (!checkable)
            return false;
        if (context.IsChecked is { } isChecked)
            return isChecked(element);
        return element.LocalName == "input" ? element.HasAttribute("checked") : IsSelectedByMarkup(element);
    }

    private static bool IsSelectedByMarkup(HtmlElement option) =>
        SelectOf(option) is { } select && !ShowsList(select)
            ? option == SelectedByMarkup(select)
            : option.HasAttribute("selected");

    /// <summary>
    /// The selectedness setting algorithm on the markup alone, for a select that shows one option: the last option marked
    /// selected is, or else the first option that is not disabled.
    /// </summary>
    internal static HtmlElement? SelectedByMarkup(HtmlElement select)
    {
        HtmlElement? lastSelected = null;
        HtmlElement? firstEnabled = null;
        foreach (HtmlElement candidate in OptionsOf(select))
        {
            if (candidate.HasAttribute("selected"))
                lastSelected = candidate;
            if (firstEnabled is null && !IsDisabled(candidate))
                firstEnabled = candidate;
        }
        return lastSelected ?? firstEnabled;
    }

    /// <summary>Whether a select shows its options as a list, of which any number may be marked.</summary>
    internal static bool ShowsList(HtmlElement select) =>
        select.HasAttribute("multiple") || int.TryParse(select.GetAttributeValue("size"), out int size) && size > 1;

    /// <summary>The options of a select in the order of the document, also those that other elements in it hold.</summary>
    internal static IEnumerable<HtmlElement> OptionsOf(HtmlElement select) =>
        select.Descendants().OfType<HtmlElement>().Where(element => element.LocalName == "option" && SelectOf(element) == select);

    /// <summary>The select that an option belongs to.</summary>
    internal static HtmlElement? SelectOf(HtmlElement option)
    {
        bool isInGroup = false;
        for (HtmlElement? ancestor = option.ParentElement; ancestor is not null; ancestor = ancestor.ParentElement)
        {
            switch (ancestor.LocalName)
            {
                case "select":
                    return ancestor;
                case "datalist" or "hr" or "option":
                case "optgroup" when isInGroup:
                    return null;
                case "optgroup":
                    isInGroup = true;
                    break;
            }
        }
        return null;
    }
}
