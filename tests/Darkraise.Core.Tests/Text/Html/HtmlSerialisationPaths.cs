using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Extensions;
using Darkraise.Text.Html.Parsing;
using Darkraise.Text.Html.Serialization;

namespace Darkraise.Tests.Text.Html;

internal enum MarkupKind
{
    Document,
    Element,
    Inner,
    Text,
}

internal sealed record PathResult(string Path, MarkupKind Kind, string Markup);

internal static class HtmlSerialisationPaths
{
    internal static IReadOnlyList<PathResult> Writer(HtmlElement element) =>
        [.. WriterEntries(DocumentOf(element), element).Select(Run)];

    internal static IReadOnlyList<PathResult> All(HtmlElement element)
    {
        var doc = DocumentOf(element);
        Assert.IsType<HtmlTextNode>(Assert.Single(element.ChildNodes));
        return [.. Entries(doc, element).Select(Run)];
    }

    internal static IReadOnlyList<(string Path, bool IsToString, bool IsWholeElement, Func<string> Write)> Deferred(
        HtmlDocument doc,
        HtmlElement element
    ) => [.. Entries(doc, element).Select(e => (e.Path, e.IsToString, e.Kind != MarkupKind.Text, e.Write))];

    private static PathResult Run((string Path, MarkupKind Kind, bool IsToString, Func<string> Write) entry) =>
        new(entry.Path, entry.Kind, entry.Write());

    private static List<(string Path, MarkupKind Kind, bool IsToString, Func<string> Write)> WriterEntries(
        HtmlDocument doc,
        HtmlElement element
    ) =>
        [
            ("HtmlWriter.Write(doc)", MarkupKind.Document, false, () => HtmlWriter.Write(doc)),
            ("HtmlWriter.WriteTo(doc)", MarkupKind.Document, false, () => ToText(w => HtmlWriter.WriteTo(doc, w))),
            (
                "HtmlWriter.WriteToStream(doc)",
                MarkupKind.Document,
                false,
                () => ToStream(doc, s => HtmlWriter.WriteToStream(doc, s))
            ),
            ("HtmlWriter.WriteAsync(doc)", MarkupKind.Document, false, () => HtmlWriter.WriteAsync(doc).GetAwaiter().GetResult()),
            (
                "HtmlWriter.WriteToAsync(doc)",
                MarkupKind.Document,
                false,
                () => ToText(w => HtmlWriter.WriteToAsync(doc, w).GetAwaiter().GetResult())
            ),
            ("HtmlWriter.Write(element)", MarkupKind.Element, false, () => HtmlWriter.Write(element)),
            ("HtmlWriter.WriteTo(element)", MarkupKind.Element, false, () => ToText(w => HtmlWriter.WriteTo(element, w))),
            (
                "HtmlWriter.WriteAsync(element)",
                MarkupKind.Element,
                false,
                () => HtmlWriter.WriteAsync(element).GetAwaiter().GetResult()
            ),
            (
                "HtmlWriter.WriteToAsync(element)",
                MarkupKind.Element,
                false,
                () => ToText(w => HtmlWriter.WriteToAsync(element, w).GetAwaiter().GetResult())
            ),
        ];

    private static List<(string Path, MarkupKind Kind, bool IsToString, Func<string> Write)> Entries(
        HtmlDocument doc,
        HtmlElement element
    )
    {
        HtmlTextNode Text() => element.ChildNodes.OfType<HtmlTextNode>().First();

        var entries = WriterEntries(doc, element);
        entries.AddRange([
            ("doc.OuterHtml", MarkupKind.Document, false, () => doc.OuterHtml),
            ("doc.InnerHtml", MarkupKind.Document, false, () => doc.InnerHtml),
            ("doc.ToHtml()", MarkupKind.Document, false, () => doc.ToHtml()),
            ("doc.ToString()", MarkupKind.Document, true, () => doc.ToString()),
            (
                "doc.Save(path)",
                MarkupKind.Document,
                false,
                () =>
                    InTemporaryFile(path =>
                    {
                        doc.Save(path);
                        return ReadFile(doc, path);
                    })
            ),
            ("doc.Save(stream)", MarkupKind.Document, false, () => ToStream(doc, doc.Save)),
            (
                "doc.SaveAsync(path)",
                MarkupKind.Document,
                false,
                () =>
                    InTemporaryFile(path =>
                    {
                        doc.SaveAsync(path).GetAwaiter().GetResult();
                        return ReadFile(doc, path);
                    })
            ),
            (
                "doc.SaveAsync(stream)",
                MarkupKind.Document,
                false,
                () => ToStream(doc, s => doc.SaveAsync(s).GetAwaiter().GetResult())
            ),
            ("element.OuterHtml", MarkupKind.Element, false, () => element.OuterHtml),
            ("element.ToString()", MarkupKind.Element, true, () => element.ToString()),
            ("new[] { element }.Html()", MarkupKind.Element, false, () => new[] { element }.Html()),
            ("element.InnerHtml", MarkupKind.Inner, false, () => element.InnerHtml),
            ("element.Html()", MarkupKind.Inner, false, () => element.Html()),
            ("text.OuterHtml", MarkupKind.Text, false, () => Text().OuterHtml),
            ("text.InnerHtml", MarkupKind.Text, false, () => Text().InnerHtml),
            ("HtmlWriter.Write(text)", MarkupKind.Text, false, () => HtmlWriter.Write(Text())),
            ("HtmlWriter.WriteTo(text)", MarkupKind.Text, false, () => ToText(w => HtmlWriter.WriteTo(Text(), w))),
        ]);
        return entries;
    }

    internal static string Wrap(PathResult result, string elementName) =>
        result.Kind is MarkupKind.Document or MarkupKind.Element
            ? result.Markup
            : "<" + elementName + ">" + result.Markup + "</" + elementName + ">";

    internal static HtmlElement Reparse(PathResult result, string elementName)
    {
        var doc = HtmlParser.Parse(Wrap(result, elementName));
        return doc.GetElementsByTagName(elementName)[0];
    }

    private static HtmlDocument DocumentOf(HtmlElement element) =>
        element.OwnerDocument ?? throw new ArgumentException("The element is not in a document.", nameof(element));

    private static string ToText(Action<TextWriter> write)
    {
        using var writer = new StringWriter();
        write(writer);
        return writer.ToString();
    }

    private static string ToStream(HtmlDocument doc, Action<Stream> write)
    {
        using var stream = new MemoryStream();
        write(stream);
        stream.Position = 0;
        using var reader = new StreamReader(stream, doc.Encoding);
        return reader.ReadToEnd();
    }

    private static string InTemporaryFile(Func<string, string> write)
    {
        var directory = Path.Combine(Path.GetTempPath(), "darkraise-html-paths-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            return write(Path.Combine(directory, "page.html"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string ReadFile(HtmlDocument doc, string path)
    {
        using var reader = new StreamReader(path, doc.Encoding);
        return reader.ReadToEnd();
    }
}
