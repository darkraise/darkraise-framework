using System.Net;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Darkraise.Documents;

/// <summary>
/// Reads XML and mends what is not well formed: elements that are not closed or closed twice, signs that are not escaped,
/// entities of HTML, prefixes nobody declared.
/// </summary>
internal static class LooseXml
{
    /// <summary>What is nested deeper is put into the element at this depth, so that a tree can be walked by recursion.</summary>
    internal const int MaxDepth = 200;

    // An element with more has its other attributes left out.
    private const int MaxAttributes = 256;

    internal static readonly XNamespace XLink = "http://www.w3.org/1999/xlink";
    internal static readonly XNamespace Ops = "http://www.idpf.org/2007/ops";

    private static readonly HashSet<string> s_void =
    [
        .. "area base br col embed hr img input link meta param source track wbr".Split(' '),
    ];

    // What ends a paragraph of HTML that is not closed.
    private static readonly HashSet<string> s_blocks =
    [
        .. "address article aside blockquote div dl fieldset figure footer form h1 h2 h3 h4 h5 h6 header hr main nav ol p pre section table ul".Split(
            ' '
        ),
    ];

    private static readonly HashSet<string> s_lines = ["p", "v", "subtitle", "text-author"];

    /// <summary>Reads a text.</summary>
    /// <param name="text">The text.</param>
    /// <param name="space">The namespace of the elements where the text does not say it.</param>
    /// <param name="isHtml">Whether the elements that HTML never closes are known.</param>
    /// <param name="isMended">Whether the text is not well formed.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    /// <returns>The root; null when there is no element.</returns>
    internal static XElement? Read(
        string text,
        XNamespace space,
        bool isHtml,
        out bool isMended,
        CancellationToken cancellationToken
    )
    {
        isMended = false;
        try
        {
            if (ReadExactly(text, space, cancellationToken) is { } root)
                return root;
        }
        catch (XmlException) { }

        isMended = true;
        return new Mender(text, space, isHtml, cancellationToken).Read();
    }

    /// <summary>The text without what XML does not allow.</summary>
    internal static string Clean(string text)
    {
        int bad = IndexOfInvalid(text, 0);
        if (bad < 0)
            return text;
        var clean = new StringBuilder(text.Length);
        for (int start = 0; ; bad = IndexOfInvalid(text, start))
        {
            clean.Append(text, start, (bad < 0 ? text.Length : bad) - start);
            if (bad < 0)
                return clean.ToString();
            start = bad + 1;
        }
    }

    private static int IndexOfInvalid(string text, int start)
    {
        for (int i = start; i < text.Length; i++)
        {
            if (XmlConvert.IsXmlChar(text[i]))
                continue;
            if (i + 1 >= text.Length || !XmlConvert.IsXmlSurrogatePair(text[i + 1], text[i]))
                return i;
            i++;
        }

        return -1;
    }

    private static XElement? ReadExactly(string text, XNamespace space, CancellationToken cancellationToken)
    {
        using var reader = XmlReader.Create(
            new StringReader(text),
            new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                IgnoreProcessingInstructions = true,
                IgnoreComments = true,
            }
        );
        XElement? root = null,
            current = null;
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (reader.NodeType)
            {
                case XmlNodeType.Element:
                    if (reader.Depth >= MaxDepth || reader.AttributeCount > MaxAttributes)
                        return null;
                    XNamespace names = reader.NamespaceURI.Length == 0 ? space : reader.NamespaceURI;
                    var element = new XElement(names + reader.LocalName);
                    bool isEmpty = reader.IsEmptyElement;
                    while (reader.MoveToNextAttribute())
                    {
                        // The names of the prefixes come again when the element is written.
                        if (reader.NamespaceURI != XNamespace.Xmlns.NamespaceName)
                            element.Add(new XAttribute((XNamespace)reader.NamespaceURI + reader.LocalName, reader.Value));
                    }

                    if (current is null)
                        root = element;
                    else
                        current.Add(element);
                    if (!isEmpty)
                        current = element;
                    break;
                case XmlNodeType.EndElement:
                    current = current!.Parent;
                    break;
                case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace:
                    current?.Add(new XText(reader.Value));
                    break;
            }
        }

        return root;
    }

    private sealed class Mender(string text, XNamespace space, bool isHtml, CancellationToken cancellationToken)
    {
        private readonly Dictionary<string, XNamespace> _prefixes = new(StringComparer.Ordinal) { ["epub"] = Ops };
        private XElement? _root;
        private XElement? _current;
        private int _depth;

        // How many elements are open that were left out because they lie too deep.
        private int _over;

        internal XElement? Read()
        {
            int at = 0;
            while (at < text.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int next = text.IndexOf('<', at);
                if (next < 0)
                    next = text.Length;
                AddText(WebUtility.HtmlDecode(text[at..next]));
                at = next < text.Length ? ReadMarkup(next) : next;
            }

            return _root;
        }

        private int ReadMarkup(int at)
        {
            ReadOnlySpan<char> rest = text.AsSpan(at);
            if (rest.StartsWith("<!--"))
                return After("-->", at + 4);
            if (rest.StartsWith("<![CDATA["))
            {
                int end = text.IndexOf("]]>", at, StringComparison.Ordinal);
                AddText(text[(at + 9)..(end < 0 ? text.Length : end)]);
                return end < 0 ? text.Length : end + 3;
            }

            if (rest.Length > 1 && rest[1] is '!' or '?')
            {
                int close = rest.IndexOf('>'),
                    inside = close < 0 ? -1 : rest[..close].IndexOf('[');
                return inside >= 0 ? After("]>", at) : After(">", at);
            }

            bool isEnd = rest.Length > 1 && rest[1] == '/';
            int start = at + (isEnd ? 2 : 1),
                stop = start;
            while (stop < text.Length && text[stop] is not ('/' or '>' or '<' or '=') && !char.IsWhiteSpace(text[stop]))
                stop++;
            string name = text[start..stop];
            if (!XmlReader.IsName(name) || !XmlReader.IsName(LocalOf(name)))
            {
                AddText("<");
                return at + 1;
            }

            if (isEnd)
            {
                Close(LocalOf(name));
                int close = text.AsSpan(stop).IndexOfAny('<', '>');
                return close < 0 ? text.Length : stop + close + (text[stop + close] == '>' ? 1 : 0);
            }

            return Open(name, stop);
        }

        private int Open(string name, int at)
        {
            var attributes = new List<(string Name, string Value)>();
            bool isEmpty = false;
            while (at < text.Length && text[at] is not ('>' or '<'))
            {
                if (text[at] == '/' || text[at] == '=' || char.IsWhiteSpace(text[at]))
                {
                    isEmpty = text[at] == '/' || (isEmpty && char.IsWhiteSpace(text[at]));
                    at++;
                    continue;
                }

                isEmpty = false;
                int start = at;
                while (at < text.Length && text[at] is not ('/' or '>' or '<' or '=') && !char.IsWhiteSpace(text[at]))
                    at++;
                string key = text[start..at];
                while (at < text.Length && char.IsWhiteSpace(text[at]))
                    at++;
                if (at >= text.Length || text[at] != '=')
                {
                    attributes.Add((key, Clean(key)));
                    continue;
                }

                at++;
                while (at < text.Length && char.IsWhiteSpace(text[at]))
                    at++;
                attributes.Add((key, ReadValue(ref at)));
            }

            if (at < text.Length && text[at] == '>')
                at++;
            string local = LocalOf(name);
            bool isVoid = isHtml && s_void.Contains(local);
            Push(name, local, attributes, isEmpty || isVoid);
            if (isHtml && !isEmpty && local is "script" or "style")
            {
                int end = text.IndexOf("</" + local, at, StringComparison.OrdinalIgnoreCase);
                AddText(text[at..(end < 0 ? text.Length : end)]);
                return end < 0 ? text.Length : end;
            }

            return at;
        }

        private string ReadValue(ref int at)
        {
            int start = at;
            if (at < text.Length && text[at] is '"' or '\'')
            {
                start++;
                int end = text.IndexOf(text[at], start),
                    tag = text.IndexOf('<', start, (end < 0 ? text.Length : end) - start);
                if (end >= 0 && tag < 0)
                {
                    at = end + 1;
                    return Clean(WebUtility.HtmlDecode(text[start..end]));
                }
            }

            at = start;
            while (at < text.Length && text[at] is not ('>' or '<' or '"' or '\'') && !char.IsWhiteSpace(text[at]))
                at++;
            string value = text[start..at];
            if (at < text.Length && text[at] is '"' or '\'')
                at++;
            return Clean(WebUtility.HtmlDecode(value));
        }

        private void Push(string name, string local, List<(string Name, string Value)> attributes, bool isEmpty)
        {
            if (_over > 0 || _depth >= MaxDepth)
            {
                _over += isEmpty ? 0 : 1;
                return;
            }

            // What follows the root is taken into it.
            if (_current is null && _root is not null)
                (_current, _depth) = (_root, 1);
            CloseBefore(local);
            foreach ((string key, string value) in attributes)
            {
                if (key.StartsWith("xmlns:", StringComparison.Ordinal) && value != XNamespace.Xmlns.NamespaceName)
                    _prefixes[key[6..]] = value;
            }

            int colon = name.IndexOf(':', StringComparison.Ordinal);
            string? own = attributes.Find(one => one.Name == "xmlns").Value;
            XNamespace names =
                own is { Length: > 0 } && own != XNamespace.Xmlns.NamespaceName ? own
                : colon > 0 && _prefixes.TryGetValue(name[..colon], out XNamespace? known) ? known
                : _current?.Name.Namespace ?? space;
            var element = new XElement(names + local);
            foreach ((string key, string value) in attributes.Take(MaxAttributes))
            {
                if (NameOf(key) is { } attribute && element.Attribute(attribute) is null)
                    element.Add(new XAttribute(attribute, value));
            }

            if (_current is null)
                _root = element;
            else
                _current.Add(element);
            if (isEmpty)
                return;
            _current = element;
            _depth++;
        }

        private XName? NameOf(string key)
        {
            string local = LocalOf(key);
            // However the name is written, and whatever its prefix is: such an attribute could not be written again.
            if (!XmlReader.IsName(local) || local == "xmlns" || key.StartsWith("xmlns:", StringComparison.OrdinalIgnoreCase))
                return null;
            int colon = key.IndexOf(':', StringComparison.Ordinal);
            if (colon < 0)
                return local;
            if (key.StartsWith("xml:", StringComparison.Ordinal))
                return XNamespace.Xml + local;
            if (_prefixes.TryGetValue(key[..colon], out XNamespace? known))
                return known + local;
            return local == "href" ? XLink + local : null;
        }

        private void CloseBefore(string local)
        {
            bool isLine = s_lines.Contains(local);
            if (!isLine && !(isHtml && (local == "li" || s_blocks.Contains(local))))
                return;
            for (XElement? open = _current; open is not null; open = open.Parent)
            {
                string name = open.Name.LocalName;
                if (local == "li" ? name is "li" : s_lines.Contains(name))
                {
                    CloseUpTo(open);
                    return;
                }

                if (name is "td" or "th" or "ul" or "ol" or "section" or "div" or "body")
                    return;
            }
        }

        private void Close(string local)
        {
            if (_over > 0)
            {
                _over--;
                return;
            }

            for (XElement? open = _current; open is not null; open = open.Parent)
            {
                if (open.Name.LocalName == local)
                {
                    CloseUpTo(open);
                    return;
                }
            }
        }

        private void CloseUpTo(XElement open)
        {
            for (; _current != open; _current = _current!.Parent)
                _depth--;
            _current = open.Parent;
            _depth--;
        }

        private void AddText(string part)
        {
            if (part.Length > 0 && _current is not null)
                _current.Add(new XText(Clean(part)));
        }

        private int After(string end, int at)
        {
            int found = text.IndexOf(end, at, StringComparison.Ordinal);
            return found < 0 ? text.Length : found + end.Length;
        }

        private string LocalOf(string name)
        {
            string local = name[(name.LastIndexOf(':') + 1)..];
            return isHtml && _current?.Name.NamespaceName != "http://www.w3.org/2000/svg" ? local.ToLowerInvariant() : local;
        }
    }
}
