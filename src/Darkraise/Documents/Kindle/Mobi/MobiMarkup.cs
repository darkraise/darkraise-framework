using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Darkraise.Imaging;
using static Darkraise.Documents.FictionBook.FictionBookNames;

namespace Darkraise.Documents.Kindle.Mobi;

/// <summary>
/// Makes XHTML of the HTML 3 of old books: attributes for the look become styles, and elements stand where XHTML allows
/// them.
/// </summary>
/// <param name="findFile">Gives the path of a file by its number, seen from the documents; null when there is none.</param>
/// <param name="findPlace">Gives the link to a place; null when there is none.</param>
internal sealed partial class MobiMarkup(Func<string, string?> findFile, Func<string, string?> findPlace)
{
    // What an element becomes; what is not here only gives its content.
    private static readonly Dictionary<string, string> s_names = new(StringComparer.Ordinal)
    {
        ["acronym"] = "abbr",
        ["big"] = "span",
        ["center"] = "div",
        ["dir"] = "ul",
        ["font"] = "span",
        ["menu"] = "ul",
        ["strike"] = "s",
        ["tt"] = "code",
    };

    private static readonly HashSet<string> s_blocks =
    [
        .. "address blockquote center dd dir div dl dt h1 h2 h3 h4 h5 h6 hr li menu ol p pre table tbody td tfoot th thead tr ul caption".Split(
            ' '
        ),
    ];

    private static readonly HashSet<string> s_inlines =
    [
        .. "a abbr acronym audio b big br cite code del dfn em font i img ins kbd q s samp small span strike strong sub sup tt u var video".Split(
            ' '
        ),
    ];

    private static readonly HashSet<string> s_dropped = [.. "guide head metadata reference script style title".Split(' ')];

    // The elements that some may only stand in.
    private static readonly Dictionary<string, string[]> s_parents = new(StringComparer.Ordinal)
    {
        ["li"] = ["ul", "ol"],
        ["dt"] = ["dl"],
        ["dd"] = ["dl"],
        ["tr"] = ["table", "tbody", "thead", "tfoot"],
        ["tbody"] = ["table"],
        ["thead"] = ["table"],
        ["tfoot"] = ["table"],
        ["caption"] = ["table"],
        ["td"] = ["tr"],
        ["th"] = ["tr"],
    };

    // How many letters of attributes may be written again, for elements that are put around each block in them.
    private const long MaxRepeated = 1L << 25;

    private readonly HashSet<XElement> _withBlocks = [];
    private long _repeated;

    /// <summary>Puts what an element has into the body of a document.</summary>
    internal void Fill(XElement body, XElement source)
    {
        foreach (XElement block in source.Descendants().Where(one => s_blocks.Contains(one.Name.LocalName)))
        {
            for (XElement? around = block.Parent; around is not null && _withBlocks.Add(around); around = around.Parent) { }
        }

        Fill(body, source, null);
    }

    private void Fill(XElement target, XElement source, Wrap? wrap)
    {
        // An element for the look that has blocks in it is put around the text of each block instead.
        XElement? run = null;
        foreach (XNode node in source.Nodes())
        {
            if (node is XText text)
            {
                if (run is null && string.IsNullOrWhiteSpace(text.Value))
                    target.Add(new XText(text.Value));
                else
                    Inline(ref run).Add(new XText(text.Value));
                continue;
            }

            if (node is not XElement element || s_dropped.Contains(element.Name.LocalName))
                continue;
            string name = element.Name.LocalName;
            if (s_blocks.Contains(name))
            {
                run = null;
                XElement block = CreateBlock(element, target);
                Place(target, block).Add(block);
                Fill(block, element, wrap);
            }
            else if (_withBlocks.Contains(element))
            {
                run = null;
                Fill(target, element, s_inlines.Contains(name) ? new Wrap(element, wrap) : wrap);
            }
            else if (s_inlines.Contains(name))
            {
                if (Create(element) is not { } inline)
                    continue;
                Inline(ref run).Add(inline);
                if (name is not ("br" or "img"))
                    Fill(inline, element, null);
            }
            else
            {
                if ((string?)element.Attribute("id") is { } id)
                    Inline(ref run).Add(new XElement(Html + "span", new XAttribute("id", id)));
                Fill(run ?? target, element, run is null ? wrap : null);
            }
        }

        XElement Inline(ref XElement? open)
        {
            if (open is not null)
                return open;
            XElement place = target;
            if (target.Name.LocalName is "ul" or "ol" or "dl" or "table" or "tbody" or "thead" or "tfoot" or "tr")
                place = Holder(target);
            return open = Open(place, wrap);
        }
    }

    // Puts the elements around a part into each other, the outermost one first.
    private XElement Open(XElement target, Wrap? wrap)
    {
        if (wrap is null)
            return target;
        target = Open(target, wrap.Outer);
        if (wrap.Depth > Wrap.MaxDepth || Create(wrap.Element) is not { } around)
            return target;
        if (wrap.IsUsed)
        {
            around.Attribute("id")?.Remove();
            _repeated += around.Attributes().Sum(attribute => (long)attribute.Value.Length);
            if (_repeated > MaxRepeated)
                throw new ImageLimitExceededException("The markup of the book gives too much when it is made valid.");
        }

        wrap.IsUsed = true;
        target.Add(around);
        return around;
    }

    // Where a list or a table has something that is no part of it.
    private static XElement Holder(XElement target)
    {
        while (true)
        {
            string name = target.Name.LocalName switch
            {
                "ul" or "ol" => "li",
                "dl" => "dd",
                "tr" => "td",
                "table" or "tbody" or "thead" or "tfoot" => "tr",
                _ => "",
            };
            if (name.Length == 0)
                return target;
            var holder = new XElement(Html + name);
            target.Add(holder);
            target = holder;
        }
    }

    private static XElement Place(XElement target, XElement block) =>
        s_parents.ContainsKey(block.Name.LocalName) ? target : Holder(target);

    private XElement CreateBlock(XElement source, XElement target)
    {
        XElement block = Create(source)!;
        string name = block.Name.LocalName;
        if (
            (s_parents.TryGetValue(name, out string[]? parents) && !parents.Contains(target.Name.LocalName))
            || (name is "p" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "pre" or "address" && _withBlocks.Contains(source))
        )
            block.Name = Html + "div";
        if (block.Name.LocalName != "li" || target.Name.LocalName != "ol")
            block.Attribute("value")?.Remove();
        return block;
    }

    private XElement? Create(XElement source)
    {
        string name = source.Name.LocalName;
        var element = new XElement(Html + s_names.GetValueOrDefault(name, name));
        var style = new StringBuilder((string?)source.Attribute("style") ?? "");
        if (style.Length > 0 && style[^1] != ';')
            style.Append(';');
        string? Of(string attribute) => (string?)source.Attribute(attribute);

        if (((Of("id") ?? (name == "a" ? Of("name") : null))?.Trim()) is { Length: > 0 } id && !id.Any(char.IsWhiteSpace))
            element.Add(new XAttribute("id", id));
        foreach (string kept in (string[])["lang", "dir", "title"])
        {
            if (Of(kept) is { Length: > 0 } value)
                element.Add(new XAttribute(kept, value));
        }

        switch (name)
        {
            case "a":
                if ((Of("filepos") is { } place ? findPlace(place) : Of("href")) is { Length: > 0 } link)
                    element.Add(new XAttribute("href", link));
                break;
            case "img":
                if (
                    ((Of("hirecindex") ?? Of("recindex") ?? Of("lowrecindex")) is not { } picture)
                    || findFile(picture) is not { } path
                )
                    return null;
                element.Add(new XAttribute("src", path), new XAttribute("alt", Of("alt") ?? ""));
                Size("width", "width");
                Size("height", "height");
                break;
            case "audio" or "video":
                if (Of("mediarecindex") is not { } sound || findFile(sound) is not { } file)
                    return null;
                element.Add(new XAttribute("src", file), new XAttribute("controls", "controls"));
                if (name == "video" && Of("recindex") is { } poster && findFile(poster) is { } still)
                    element.Add(new XAttribute("poster", still));
                break;
            case "font":
                if (Of("size") is { } size && SizeOf(size.Trim()) is { } letters)
                    style.Append("font-size: ").Append(letters).Append(';');
                Colour("color", "color");
                if (Of("face") is { } face && FacePattern().IsMatch(face))
                    style.Append("font-family: ").Append(face).Append(';');
                break;
            case "big":
                style.Append("font-size: larger;");
                break;
            case "center":
                style.Append("text-align: center;");
                break;
            case "hr" or "table":
                Size("width", "width");
                break;
            case "td" or "th":
                Size("width", "width");
                foreach (string span in (string[])["colspan", "rowspan"])
                {
                    if (
                        int.TryParse(Of(span), NumberStyles.None, CultureInfo.InvariantCulture, out int cells)
                        && cells is > 1 and <= 1000
                    )
                        element.Add(new XAttribute(span, cells));
                }

                break;
            case "ol" when int.TryParse(Of("start"), CultureInfo.InvariantCulture, out int start):
                element.Add(new XAttribute("start", start));
                break;
            case "li" when int.TryParse(Of("value"), CultureInfo.InvariantCulture, out int number):
                element.Add(new XAttribute("value", number));
                break;
        }

        if (s_blocks.Contains(name) && name is not ("hr" or "table" or "td" or "th" or "tr"))
        {
            // The names mean something else in these books: the space before a block, and its first line.
            Size("height", "margin-top");
            Size("width", "text-indent");
        }

        Colour("bgcolor", "background-color");
        if (Of("align")?.Trim().ToLowerInvariant() is { } align)
        {
            if (align is "left" or "right" && name is "img" or "table")
                style.Append("float: ").Append(align).Append(';');
            else if (align is "left" or "right" or "center" or "justify" && s_blocks.Contains(name))
                style.Append(name is "table" or "hr" ? "margin-left: auto; margin-right: auto;" : $"text-align: {align};");
        }

        if (Of("valign")?.Trim().ToLowerInvariant() is ("top" or "middle" or "bottom" or "baseline") and var vertical)
            style.Append("vertical-align: ").Append(vertical).Append(';');
        if (style.Length > 0)
            element.Add(new XAttribute("style", style.ToString()));
        return element;

        void Size(string attribute, string property)
        {
            if (Of(attribute) is { Length: <= 32 } value && LengthPattern().Match(value) is { Success: true } length)
            {
                string unit = length.Groups[2].Value.ToLowerInvariant();
                style
                    .Append(property)
                    .Append(": ")
                    .Append(length.Groups[1].Value)
                    .Append(unit.Length == 0 ? "px" : unit)
                    .Append(';');
            }
        }

        void Colour(string attribute, string property)
        {
            if (Of(attribute)?.Trim() is { } colour && ColourPattern().IsMatch(colour))
                style.Append(property).Append(": ").Append(colour).Append(';');
        }
    }

    private static string? SizeOf(string size) =>
        size switch
        {
            "1" => "x-small",
            "2" => "small",
            "3" => null,
            "4" => "large",
            "5" => "x-large",
            "6" => "xx-large",
            "7" => "xxx-large",
            ['+', ..] => "larger",
            ['-', ..] => "smaller",
            _ => null,
        };

    [GeneratedRegex(@"^\s*(-?\d{1,5}(?:\.\d{1,5})?)\s*(em|ex|pt|px|pc|mm|cm|in|%|)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex LengthPattern();

    [GeneratedRegex("^(?:#[0-9a-fA-F]{3}|#[0-9a-fA-F]{6}|[a-zA-Z]{3,20})$")]
    private static partial Regex ColourPattern();

    [GeneratedRegex(@"^[\w ,'-]{1,200}$")]
    private static partial Regex FacePattern();

    /// <summary>An element for the look that is put around each part of its content.</summary>
    private sealed class Wrap(XElement element, Wrap? outer)
    {
        internal const int MaxDepth = 8;

        internal XElement Element => element;

        internal Wrap? Outer => outer;

        internal int Depth { get; } = outer is null ? 1 : outer.Depth + 1;

        /// <summary>Whether a part has the name of the element already.</summary>
        internal bool IsUsed { get; set; }
    }
}
