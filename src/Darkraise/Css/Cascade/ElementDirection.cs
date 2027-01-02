using Darkraise.Css.Selectors;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Unicode;

namespace Darkraise.Css.Cascade;

/// <summary>What an element's markup says of its direction.</summary>
internal enum DirectionState : byte
{
    None,
    LeftToRight,
    RightToLeft,
    Auto,
}

/// <summary>
/// The direction an element has from its <c>dir</c> attribute, its kind and its text (HTML §3.2.6.4), as Chrome finds it.
/// </summary>
internal static class ElementDirection
{
    internal static DirectionState StateOf(HtmlElement element)
    {
        if (element.IsSvg)
            return DirectionState.None;
        if (element.GetAttributeValue("dir") is { } dir)
        {
            if (dir.Equals("ltr", StringComparison.OrdinalIgnoreCase))
                return DirectionState.LeftToRight;
            if (dir.Equals("rtl", StringComparison.OrdinalIgnoreCase))
                return DirectionState.RightToLeft;
            if (dir.Equals("auto", StringComparison.OrdinalIgnoreCase))
                return DirectionState.Auto;
        }
        return element.LocalName == "bdi" ? DirectionState.Auto
            : element.LocalName == "input" && IsType(element, "tel") ? DirectionState.LeftToRight
            : DirectionState.None;
    }

    // Whether the direction of an element around this one does not ask the text in it.
    internal static bool IsSkipped(HtmlElement element) =>
        !element.IsSvg
        && (
            element.LocalName is "bdi" or "script" or "style" or "textarea"
            || element.HasAttribute("dir") && StateOf(element) != DirectionState.None
        );

    // Whether the first letter of a strong direction in an element of the Auto state is one from right to left. A field's value
    // is its markup's: what a reader typed or a script set is known to the page alone.
    internal static bool IsRightToLeft(HtmlElement element, ISelectorMeter? meter)
    {
        if (element.LocalName == "input")
            return HoldsText(element) && FirstStrong(element.GetAttributeValue("value"), meter) == true;
        HtmlNode? at = element.FirstChild;
        while (at is not null)
        {
            meter?.Step(1);
            if (at is HtmlTextNode text && FirstStrong(text.Text, meter) is { } isRightToLeft)
                return isRightToLeft;
            if (at is HtmlElement inner && !IsSkipped(inner) && inner.FirstChild is { } first)
            {
                at = first;
                continue;
            }
            while (at.NextSibling is null)
            {
                at = at.ParentNode!;
                if (at == element)
                    return false;
            }
            at = at.NextSibling;
        }
        return false;
    }

    // Null for a text without a letter that has a direction.
    internal static bool? FirstStrong(string? text, ISelectorMeter? meter)
    {
        if (text is null)
            return null;
        bool? isRightToLeft = null;
        int i = 0;
        while (i < text.Length && isRightToLeft is null)
        {
            isRightToLeft = UnicodeProperties.GetBidiClass(Utf16.Read(text, i, out int width)) switch
            {
                BidiClass.L => false,
                BidiClass.R or BidiClass.AL => true,
                _ => null,
            };
            i += width;
        }
        meter?.Step(i >> 6);
        return isRightToLeft;
    }

    private static bool IsType(HtmlElement input, string type) =>
        type.Equals(input.GetAttributeValue("type"), StringComparison.OrdinalIgnoreCase);

    private static bool HoldsText(HtmlElement input) =>
        input.GetAttributeValue("type")?.ToLowerInvariant()
            is not (
                "checkbox"
                or "radio"
                or "range"
                or "color"
                or "file"
                or "image"
                or "number"
                or "date"
                or "time"
                or "datetime-local"
                or "month"
                or "week"
            );
}
