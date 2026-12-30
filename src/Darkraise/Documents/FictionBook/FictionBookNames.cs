using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Darkraise.Documents.FictionBook;

/// <summary>The names of a FictionBook and what its parts are called in XHTML.</summary>
internal static class FictionBookNames
{
    internal static readonly XNamespace Book = "http://www.gribuser.ru/xml/fictionbook/2.0";
    internal static readonly XNamespace Html = "http://www.w3.org/1999/xhtml";

    /// <summary>The elements that HTML has under another name.</summary>
    internal static readonly (string Book, string Html)[] Inline =
    [
        ("strong", "strong"),
        ("emphasis", "em"),
        ("strikethrough", "s"),
        ("sub", "sub"),
        ("sup", "sup"),
        ("code", "code"),
    ];

    /// <summary>The children with a name, whatever namespace a file gives them.</summary>
    internal static IEnumerable<XElement> Named(this XContainer? parent, string name) =>
        parent?.Elements().Where(one => one.Name.LocalName == name) ?? [];

    internal static XElement? First(this XContainer? parent, string name) => parent.Named(name).FirstOrDefault();

    internal static string? Text(this XElement? element) =>
        element?.Value is { } text && Collapse(text) is { Length: > 0 } collapsed ? collapsed : null;

    /// <summary>What an element links to, whichever prefix a file has for it.</summary>
    internal static string? Link(this XElement element) =>
        element.Attributes().FirstOrDefault(one => one.Name.LocalName == "href")?.Value.Trim();

    /// <summary>A text with each run of white space as one space, and none at its ends.</summary>
    internal static string Collapse(string text) =>
        string.Join(' ', text.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries));

    /// <summary>An identifier as XML allows it, which is not in use.</summary>
    internal static string Identify(string? wish, string otherwise, IdentifierSet used)
    {
        string id = wish is { Length: > 0 and < 200 } ? Clean(wish) : otherwise;
        return used.TryTake(id) ? id : used.Number(otherwise);
    }

    private static string Clean(string wish)
    {
        var id = new StringBuilder(wish.Length + 1);
        foreach (char letter in wish)
            id.Append(XmlConvert.IsNCNameChar(letter) ? letter : '_');
        return XmlConvert.IsStartNCNameChar(id[0]) ? id.ToString() : "_" + id;
    }
}

/// <summary>The identifiers that a file has.</summary>
internal sealed class IdentifierSet(IEqualityComparer<string> comparer)
{
    private readonly HashSet<string> _used = new(comparer);
    private int _last;

    internal bool TryTake(string id) => _used.Add(id);

    /// <summary>One with a number behind it. The numbers only grow, so that each is tried once.</summary>
    internal string Number(string start)
    {
        while (true)
        {
            string id = string.Create(CultureInfo.InvariantCulture, $"{start}-{++_last}");
            if (_used.Add(id))
                return id;
        }
    }
}
