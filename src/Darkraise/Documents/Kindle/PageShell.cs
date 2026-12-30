using System.Xml.Linq;
using Darkraise.Documents.Epub.Validation;
using static Darkraise.Documents.FictionBook.FictionBookNames;

namespace Darkraise.Documents.Kindle;

/// <summary>Writes what stands around the body of a document that is made.</summary>
internal static class PageShell
{
    internal static string Write(string title, string? language, string stylePath, XElement body)
    {
        var root = new XElement(
            Html + "html",
            language is null ? null : new XAttribute("lang", language),
            language is null ? null : new XAttribute(XNamespace.Xml + "lang", language),
            new XElement(
                Html + "head",
                new XElement(Html + "title", title),
                new XElement(
                    Html + "link",
                    new XAttribute("rel", "stylesheet"),
                    new XAttribute("type", MediaTypes.Css),
                    new XAttribute("href", stylePath)
                )
            ),
            body
        );
        return $"<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<!DOCTYPE html>\n{root.ToString(SaveOptions.DisableFormatting)}\n";
    }
}
