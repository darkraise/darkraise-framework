using Darkraise.Css;
using Darkraise.Layout;
using Darkraise.Text.Html.Core;

namespace Darkraise.Documents.Rendering;

public sealed partial class BookPages
{
    private const int MostWrappers = 32;

    // Whether the lines of the pages are vertical. Where the body is horizontal and all it holds is vertical, as in books whose
    // styles are all on classes, the pages are made vertical too: they could not show one box that goes on to the side.
    private bool IsVertical()
    {
        if (_page is not { Document.DocumentElement: { } root, Document.Body: { } body, Styles: { } styles })
            return false;
        WritingMode mode = ModeOfPage();
        if (mode == WritingMode.Horizontal && _fixedSize is null && ModeIn(body, styles) is { } inner)
        {
            string name = inner == WritingMode.VerticalRl ? "vertical-rl" : "vertical-lr";
            body.SetAttribute("style", $"{body.GetAttributeValue("style")}; writing-mode: {name}");
            mode = ModeOfPage();
        }

        if (mode == WritingMode.Horizontal)
            return false;
        // The width of what a picture is in may come from the picture, so its percentages do not keep it on a page.
        if (
            _fixedSize is null
            && root.DescendantElements().FirstOrDefault(element => element.LocalName == "style")
                is { FirstChild: HtmlTextNode sheet }
        )
            sheet.Text += " img, svg, video { max-width: 100vw }";
        return true;

        WritingMode ModeOfPage() => BoxFlows.OfPage(styles, root, styles.GetComputedStyle(root)).Mode;
    }

    // The vertical mode of everything in an element, which may be in one element in it; null when there is no such mode.
    private static WritingMode? ModeIn(HtmlElement around, StyleEngine styles)
    {
        for (int i = 0; i < MostWrappers; i++)
        {
            WritingMode? mode = null;
            HtmlElement? only = null;
            int count = 0;
            foreach (HtmlNode node in around.ChildNodes)
            {
                if (node is HtmlTextNode text && !string.IsNullOrWhiteSpace(text.Text))
                    return null;
                if (node is not HtmlElement element)
                    continue;
                ComputedStyle style = styles.GetComputedStyle(element);
                if (style.Keyword(BoxStyles.Display) == "none")
                    continue;
                if (count++ > 0 && style.Flow.Mode != mode)
                    return null;
                mode = style.Flow.Mode;
                only = element;
            }

            if (mode != WritingMode.Horizontal)
                return mode;
            if (count != 1)
                return null;
            around = only!;
        }

        return null;
    }
}
