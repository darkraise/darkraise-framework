using System.Text;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Unicode;

namespace Darkraise.Web;

/// <summary>
/// The directionality of a form's controls (HTML §3.2.6.4), which a <c>dirname</c> attribute sends. What the text of an
/// element around them says is kept, so that a form with many of them reads it once.
/// </summary>
internal sealed class FormSubmissionDirection
{
    private readonly Dictionary<HtmlElement, bool> _byText = new(ReferenceEqualityComparer.Instance);

    internal bool IsRightToLeft(HtmlElement control, string value)
    {
        switch (DirectionOf(control))
        {
            case "ltr":
                return false;
            case "rtl":
                return true;
            case "auto":
                return StartsRightToLeft(value) == true;
        }
        for (HtmlElement? e = control.ParentElement; e is not null; e = e.ParentElement)
        {
            Heap.Step();
            string? direction = DirectionOf(e);
            if (direction == "auto" || direction is null && e.LocalName == "bdi")
            {
                if (!_byText.TryGetValue(e, out bool known))
                    _byText[e] = known = ReadsRightToLeft(e);
                return known;
            }
            if (direction is not null)
                return direction == "rtl";
        }
        return false;
    }

    // Null for an attribute that is missing or says nothing known.
    private static string? DirectionOf(HtmlElement element) =>
        element.GetAttributeValue("dir")?.ToLowerInvariant() is ("ltr" or "rtl" or "auto") and var direction ? direction : null;

    // By the first letter with a direction in the element, but for the parts that have a direction of their own.
    private static bool ReadsRightToLeft(HtmlElement element)
    {
        HtmlNode? node = element.FirstChild;
        while (node is not null)
        {
            Heap.Step();
            if (node is HtmlTextNode text && StartsRightToLeft(text.Text) is { } found)
                return found;
            bool isApart =
                node is HtmlElement { LocalName: "bdi" or "script" or "style" or "textarea" }
                || node is HtmlElement inner && DirectionOf(inner) is not null;
            if (!isApart && node.FirstChild is { } child)
            {
                node = child;
                continue;
            }
            while (node is not null && node.NextSibling is null)
                node = ReferenceEquals(node.ParentNode, element) ? null : node.ParentNode;
            node = node?.NextSibling;
        }
        return false;
    }

    // Null for a text without a letter that has a direction.
    private static bool? StartsRightToLeft(string text)
    {
        Heap.StepText(text.Length);
        foreach (Rune rune in text.EnumerateRunes())
            switch (UnicodeProperties.GetBidiClass(rune.Value))
            {
                case BidiClass.L:
                    return false;
                case BidiClass.R or BidiClass.AL:
                    return true;
            }
        return null;
    }
}
