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
    internal static IReadOnlyList<PathResult> Writer(HtmlElement element)
    {
        var doc = DocumentOf(element);
        return
        [
            new("HtmlWriter.Write(doc)", MarkupKind.Document, HtmlWriter.Write(doc)),
            new("HtmlWriter.WriteTo(doc)", MarkupKind.Document, ToText(w => HtmlWriter.WriteTo(doc, w))),
            new("HtmlWriter.WriteToStream(doc)", MarkupKind.Document, ToStream(doc, s => HtmlWriter.WriteToStream(doc, s))),
            new("HtmlWriter.WriteAsync(doc)", MarkupKind.Document, HtmlWriter.WriteAsync(doc).GetAwaiter().GetResult()),
            new(
                "HtmlWriter.WriteToAsync(doc)",
                MarkupKind.Document,
                ToText(w => HtmlWriter.WriteToAsync(doc, w).GetAwaiter().GetResult())
            ),
            new("HtmlWriter.Write(element)", MarkupKind.Element, HtmlWriter.Write(element)),
            new("HtmlWriter.WriteTo(element)", MarkupKind.Element, ToText(w => HtmlWriter.WriteTo(element, w))),
            new("HtmlWriter.WriteAsync(element)", MarkupKind.Element, HtmlWriter.WriteAsync(element).GetAwaiter().GetResult()),
            new(
                "HtmlWriter.WriteToAsync(element)",
                MarkupKind.Element,
                ToText(w => HtmlWriter.WriteToAsync(element, w).GetAwaiter().GetResult())
            ),
        ];
    }

    internal static IReadOnlyList<PathResult> All(HtmlElement element)
    {
        var doc = DocumentOf(element);
        var text = Assert.IsType<HtmlTextNode>(Assert.Single(element.ChildNodes));
        var results = new List<PathResult>(Writer(element))
        {
            new("doc.OuterHtml", MarkupKind.Document, doc.OuterHtml),
            new("doc.InnerHtml", MarkupKind.Document, doc.InnerHtml),
            new("doc.ToHtml()", MarkupKind.Document, doc.ToHtml()),
            new("doc.ToString()", MarkupKind.Document, doc.ToString()),
        };

        var directory = Path.Combine(Path.GetTempPath(), "darkraise-html-paths-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var savePath = Path.Combine(directory, "save.html");
            doc.Save(savePath);
            results.Add(new("doc.Save(path)", MarkupKind.Document, ReadFile(doc, savePath)));
            results.Add(new("doc.Save(stream)", MarkupKind.Document, ToStream(doc, doc.Save)));
            var saveAsyncPath = Path.Combine(directory, "save-async.html");
            doc.SaveAsync(saveAsyncPath).GetAwaiter().GetResult();
            results.Add(new("doc.SaveAsync(path)", MarkupKind.Document, ReadFile(doc, saveAsyncPath)));
            results.Add(
                new("doc.SaveAsync(stream)", MarkupKind.Document, ToStream(doc, s => doc.SaveAsync(s).GetAwaiter().GetResult()))
            );
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }

        results.Add(new("element.OuterHtml", MarkupKind.Element, element.OuterHtml));
        results.Add(new("element.ToString()", MarkupKind.Element, element.ToString()));
        results.Add(new("new[] { element }.Html()", MarkupKind.Element, new[] { element }.Html()));
        results.Add(new("element.InnerHtml", MarkupKind.Inner, element.InnerHtml));
        results.Add(new("element.Html()", MarkupKind.Inner, element.Html()));
        results.Add(new("text.OuterHtml", MarkupKind.Text, text.OuterHtml));
        results.Add(new("text.InnerHtml", MarkupKind.Text, text.InnerHtml));
        results.Add(new("HtmlWriter.Write(text)", MarkupKind.Text, HtmlWriter.Write(text)));
        results.Add(new("HtmlWriter.WriteTo(text)", MarkupKind.Text, ToText(w => HtmlWriter.WriteTo(text, w))));
        return results;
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

    private static string ReadFile(HtmlDocument doc, string path)
    {
        using var reader = new StreamReader(path, doc.Encoding);
        return reader.ReadToEnd();
    }
}
