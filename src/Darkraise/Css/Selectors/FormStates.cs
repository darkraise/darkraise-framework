using System.Globalization;
using Darkraise.Text.Html.Core;

namespace Darkraise.Css.Selectors;

// The HTML standard's :checked, :disabled and :enabled (§4.16.3) as the markup gives them.
internal static class FormStates
{
    internal static bool CanBeDisabled(HtmlElement element) =>
        element.LocalName is "button" or "input" or "select" or "textarea" or "optgroup" or "option" or "fieldset";

    internal static bool IsDisabled(HtmlElement element, SelectorContext? context = null) =>
        element.LocalName switch
        {
            "button" or "input" or "select" or "textarea" or "fieldset" => element.HasAttribute("disabled")
                || InDisabledFieldset(element, context),
            "optgroup" => element.HasAttribute("disabled"),
            "option" => element.HasAttribute("disabled")
                || element.ParentElement is { LocalName: "optgroup" } group && group.HasAttribute("disabled"),
            _ => false,
        };

    // A disabled fieldset disables what it holds, except what is inside its first legend child.
    private static bool InDisabledFieldset(HtmlElement element, SelectorContext? context)
    {
        HtmlElement child = element;
        for (
            HtmlElement? ancestor = element.ParentElement;
            ancestor is not null;
            child = ancestor, ancestor = ancestor.ParentElement
        )
        {
            context?.Meter?.Step(1);
            if (ancestor.LocalName != "fieldset" || !ancestor.HasAttribute("disabled"))
                continue;
            if (child.LocalName != "legend" || !IsFirstOfType(child, context))
                return true;
        }
        return false;
    }

    private static bool IsFirstOfType(HtmlElement element, SelectorContext? context)
    {
        if (context?.Siblings is { } siblings)
            return siblings.IndexOf(element, NthKind.OfType, context) == 1;
        for (HtmlNode? node = element.PreviousSibling; node is not null; node = node.PreviousSibling)
        {
            context?.Meter?.Step(1);
            if (node is HtmlElement sibling && sibling.LocalName == element.LocalName)
                return false;
        }
        return true;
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
        return element.LocalName == "input" ? element.HasAttribute("checked") : IsSelectedByMarkup(element, context.Meter);
    }

    internal static bool IsIndeterminate(HtmlElement element, SelectorContext context) =>
        element.LocalName switch
        {
            "progress" => !element.HasAttribute(ProgressValue),
            "input" => context.IsIndeterminate?.Invoke(element) == true,
            _ => false,
        };

    // The attribute whose lack makes a progress bar :indeterminate.
    internal const string ProgressValue = "value";

    // The selectedness setting algorithm on the markup alone: in a select showing one option, the last option marked
    // selected is, or else the first option that is not disabled.
    private static bool IsSelectedByMarkup(HtmlElement option, ISelectorMeter? meter)
    {
        HtmlElement? select = option.ParentElement switch
        {
            { LocalName: "select" } parent => parent,
            { LocalName: "optgroup", ParentElement: { LocalName: "select" } parent } => parent,
            _ => null,
        };
        if (select is null || select.HasAttribute("multiple") || DisplaySize(select) > 1)
            return option.HasAttribute("selected");

        HtmlElement? lastSelected = null;
        HtmlElement? firstEnabled = null;
        foreach (HtmlElement candidate in Options(select, meter))
        {
            if (candidate.HasAttribute("selected"))
                lastSelected = candidate;
            if (firstEnabled is null && !IsDisabled(candidate))
                firstEnabled = candidate;
        }
        return option == (lastSelected ?? firstEnabled);
    }

    private static int DisplaySize(HtmlElement select) =>
        int.TryParse(select.GetAttributeValue("size"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int size)
        && size > 0
            ? size
            : 1;

    private static IEnumerable<HtmlElement> Options(HtmlElement select, ISelectorMeter? meter)
    {
        meter?.Step(select.ChildCount);
        foreach (HtmlElement child in select.Children)
        {
            if (child.LocalName == "option")
                yield return child;
            else if (child.LocalName == "optgroup")
            {
                meter?.Step(child.ChildCount);
                foreach (HtmlElement grandchild in child.Children)
                    if (grandchild.LocalName == "option")
                        yield return grandchild;
            }
        }
    }
}
