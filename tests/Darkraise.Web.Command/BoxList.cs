using System.Globalization;
using Darkraise.Layout;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Command;

// Every element's border box in the viewport, a line each: its path, then x, y, width and height, or - for one without a box.
// With the lines follow how many lines the element's own text is on and, for an inline element, each of its parts.
// The paths are those of tools/webview/reference.mjs, and as there head and what an svg holds are left out.
internal static class BoxList
{
    internal static void Write(HtmlDocument document, DocumentLayout layout, bool withLines, BoundedText output)
    {
        if (document.DocumentElement is not { } root)
            return;
        // The path is of the parent: one string for all its children, however many there are.
        var pending = new Stack<(HtmlElement Element, string Path, int Index)>();
        pending.Push((root, "", 1));
        while (!output.IsCut && pending.TryPop(out (HtmlElement Element, string Path, int Index) at))
        {
            string path = string.Create(CultureInfo.InvariantCulture, $"{at.Path}/{at.Element.LocalName}[{at.Index}]");
            output.WriteLine(path + "\t" + Shown(layout.BorderBox(at.Element)) + (withLines ? Lines(layout, at.Element) : ""));
            if (at.Element.LocalName != "svg")
                PushChildren(at.Element, path, pending);
        }
    }

    private static string Lines(DocumentLayout layout, HtmlElement element) =>
        string.Create(CultureInfo.InvariantCulture, $"\t{layout.LineCount(element)}\t")
        + (
            layout.BoxOf(element) is { Kind: BoxKind.Inline }
                ? string.Join(';', layout.PartsOf(element).Select(part => Shown(layout.Placed(element, part))))
                : ""
        );

    private static string Shown(LayoutRect? box) =>
        box is { } rect
            ? string.Create(CultureInfo.InvariantCulture, $"{rect.X:0.##} {rect.Y:0.##} {rect.Width:0.##} {rect.Height:0.##}")
            : "-";

    private static void PushChildren(
        HtmlElement parent,
        string path,
        Stack<(HtmlElement Element, string Path, int Index)> pending
    )
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var children = new List<(HtmlElement Element, int Index)>();
        for (HtmlElement? child = parent.FirstElementChild; child is not null; child = child.NextElementSibling)
        {
            if (child.LocalName == "head")
                continue;
            int index = counts[child.LocalName] = counts.GetValueOrDefault(child.LocalName) + 1;
            children.Add((child, index));
        }
        for (int i = children.Count - 1; i >= 0; i--)
            pending.Push((children[i].Element, path, children[i].Index));
    }
}
