// The rules follow HtmlSanitizer 9 (MIT License, Copyright (c) 2013-2016 Michael Ganss) and DOMPurify 3 (Apache License 2.0,
// Copyright (c) Cure53 and other contributors).

using System.Buffers;
using System.Text;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;
using Darkraise.Text.Html.Serialization;

namespace Darkraise.Text.Html.Sanitizing;

/// <summary>
/// Makes HTML from strangers harmless to show in a page: only elements, attributes and addresses that are known to run
/// nothing are kept. Instances may be used by several threads at once.
/// </summary>
/// <remarks>
/// The result is written anew from what was read, with every text and value escaped. It has no comments and no elements
/// that a browser reads by other rules than plain HTML, so that a browser cannot take it for something else than what was
/// checked.
/// </remarks>
public sealed class HtmlSanitizer
{
    // Their content is no HTML, or belongs to a page of its own: it goes with them.
    private static readonly HashSet<string> s_dropped = new(
        (
            "annotation-xml frameset iframe math noembed noframes noscript plaintext script style svg template textarea title xmp"
        ).Split(' '),
        StringComparer.OrdinalIgnoreCase
    );

    // What is in them stays, but they load or send something, or a browser reads them by other rules.
    private static readonly HashSet<string> s_unwrapped = new(
        (
            "applet base body button canvas embed form frame head html isindex keygen link meta object optgroup option "
            + "param select selectedcontent"
        ).Split(' '),
        StringComparer.OrdinalIgnoreCase
    );

    private static readonly string[] s_scripts = ["javascript", "vbscript", "data"];

    private static readonly HashSet<string> s_addresses = new(
        (
            "action archive background cite classid codebase data dynsrc formaction href icon longdesc lowsrc manifest ping "
            + "poster profile src usemap xlink:href"
        ).Split(' '),
        StringComparer.OrdinalIgnoreCase
    );

    // Lists of addresses, or whole pages.
    private static readonly HashSet<string> s_droppedAttributes = new(
        ["srcdoc", "srcset", "imagesrcset", "style", "http-equiv"],
        StringComparer.OrdinalIgnoreCase
    );

    private static readonly SearchValues<char> s_escaped = SearchValues.Create("&<>\"\u00a0");
    private static readonly SearchValues<char> s_schemeEnds = SearchValues.Create(":/\\?#");
    private static readonly SearchValues<char> s_styleLetters = SearchValues.Create(
        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 #%.,+-()"
    );

    private static readonly SearchValues<char> s_nameLetters = SearchValues.Create(
        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_"
    );

    private readonly HashSet<string> _tags;
    private readonly HashSet<string> _attributes;
    private readonly HashSet<string> _styles;
    private readonly HashSet<string> _schemes;
    private readonly HtmlSanitizerOptions _options;

    /// <summary>Makes a sanitizer.</summary>
    /// <param name="options">What it keeps; null for <see cref="HtmlSanitizerOptions.Default"/>.</param>
    public HtmlSanitizer(HtmlSanitizerOptions? options = null)
    {
        _options = options ?? HtmlSanitizerOptions.Default;
        _tags = new(_options.AllowedTags, StringComparer.OrdinalIgnoreCase);
        _attributes = new(_options.AllowedAttributes, StringComparer.OrdinalIgnoreCase);
        _styles = new(_options.AllowedStyles, StringComparer.OrdinalIgnoreCase);
        _schemes = new(_options.AllowedSchemes, StringComparer.OrdinalIgnoreCase);
        _tags.ExceptWith(s_dropped);
        _tags.ExceptWith(s_unwrapped);
        _schemes.ExceptWith(s_scripts);
        _attributes.ExceptWith(s_droppedAttributes);
    }

    /// <summary>The sanitizer with <see cref="HtmlSanitizerOptions.Default"/>.</summary>
    public static HtmlSanitizer Default { get; } = new();

    /// <summary>Gives the harmless part of some HTML.</summary>
    /// <param name="html">What belongs into the body of a page. Any text will do.</param>
    /// <returns>
    /// The HTML that is left. What is beyond the parser's limits (<see cref="HtmlParserOptions.MaxNodes"/> and the others) is
    /// not in it.
    /// </returns>
    public string Sanitize(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        HtmlNode root = HtmlParser.ParseFragment(html);
        var output = new StringBuilder(html.Length);
        HtmlNode node = root;
        while (true)
        {
            if (Enter(node, output) && node.FirstChild is { } first)
            {
                node = first;
                continue;
            }

            while (true)
            {
                if (node is HtmlElement { IsVoidElement: false } element && IsKept(element))
                    output.Append("</").Append(element.LocalName).Append('>');
                if (node == root)
                    return output.ToString();
                if (node.NextSibling is { } next)
                {
                    node = next;
                    break;
                }

                node = node.ParentNode!;
            }
        }
    }

    /// <summary>Gives an address that runs nothing when it is followed or shown; null when this one may.</summary>
    /// <param name="address">The address, without the escapes of HTML.</param>
    /// <param name="isImage">Whether it is that of a picture.</param>
    internal string? CleanAddress(string address, bool isImage)
    {
        if (!IsAllowed(address, isImage))
            return null;
        string trimmed = address.Trim();
        return trimmed.Length > 1 && trimmed[0] == '#' ? "#" + AddPrefix(trimmed[1..]) : address;
    }

    private bool IsAllowed(string address, bool isImage)
    {
        // Browsers leave spaces out before they look for a scheme.
        string plain = address.AsSpan().ContainsAnyInRange('\0', ' ')
            ? string.Concat(address.Where(character => character > ' '))
            : address;
        int end = plain.AsSpan().IndexOfAny(s_schemeEnds);
        if (end < 0 || plain[end] != ':')
            return true;
        return _schemes.Contains(plain[..end]) || (isImage && _options.AllowDataImages && IsPicture(plain));
    }

    private static bool IsPicture(string address)
    {
        ReadOnlySpan<char> type = address.AsSpan();
        if (!type.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
            return false;
        type = type["data:image/".Length..];
        int end = type.IndexOfAny(';', ',');
        type = end < 0 ? type : type[..end];
        return type.Equals("png", StringComparison.OrdinalIgnoreCase)
            || type.Equals("jpeg", StringComparison.OrdinalIgnoreCase)
            || type.Equals("gif", StringComparison.OrdinalIgnoreCase)
            || type.Equals("webp", StringComparison.OrdinalIgnoreCase);
    }

    private bool IsKept(HtmlElement element) => _tags.Contains(element.LocalName) && IsName(element.LocalName);

    // A name of the caller's is written as it is.
    private static bool IsName(string name) => !name.AsSpan().ContainsAnyExcept(s_nameLetters) && char.IsAsciiLetter(name[0]);

    /// <returns>Whether its children are looked at.</returns>
    private bool Enter(HtmlNode node, StringBuilder output)
    {
        if (node is HtmlTextNode text)
        {
            Escape(text.NodeValue, output);
            return false;
        }

        if (node is not HtmlElement element)
            return node.NodeType is not HtmlNodeType.Comment;
        if (s_dropped.Contains(element.LocalName))
            return false;
        if (!IsKept(element))
            return true;
        bool isInput = element.LocalName.Equals("input", StringComparison.OrdinalIgnoreCase);
        if (isInput && !element.GetAttribute("type").Equals("checkbox", StringComparison.OrdinalIgnoreCase))
            return false;
        output.Append('<').Append(element.LocalName);
        if (isInput)
            output
                .Append(" type=\"checkbox\"")
                .Append(element.HasAttribute("checked") ? " checked=\"\"" : "")
                .Append(" disabled=\"\"");
        else
            WriteAttributes(element, output);
        output.Append(element.IsVoidElement ? " />" : ">").Append(HtmlWriter.LosesFirstLineBreak(element) ? "\n" : "");
        return !element.IsVoidElement;
    }

    private void WriteAttributes(HtmlElement element, StringBuilder output)
    {
        foreach (HtmlAttribute attribute in element.Attributes)
        {
            string name = attribute.Name;
            string? value = attribute.Value ?? "";
            if (name.Equals("style", StringComparison.OrdinalIgnoreCase) && _styles.Count > 0)
                value = CleanStyle(value);
            else if (name.Equals("class", StringComparison.OrdinalIgnoreCase) && !_attributes.Contains(name))
                value = CleanClass(element, value);
            else if (!_attributes.Contains(name) || !IsName(name) || name.StartsWith("on", StringComparison.OrdinalIgnoreCase))
                continue;
            else if (s_addresses.Contains(name))
                value = CleanAddress(
                    value,
                    name.Equals("src", StringComparison.OrdinalIgnoreCase)
                        && element.LocalName.Equals("img", StringComparison.OrdinalIgnoreCase)
                );
            else if (
                name.Equals("id", StringComparison.OrdinalIgnoreCase) || name.Equals("name", StringComparison.OrdinalIgnoreCase)
            )
                value = value.Length == 0 ? null : AddPrefix(value);
            if (value is null)
                continue;
            output.Append(' ').Append(name).Append("=\"");
            Escape(value, output);
            output.Append('"');
        }
    }

    private string AddPrefix(string name) =>
        name.StartsWith(_options.IdPrefix, StringComparison.Ordinal) ? name : _options.IdPrefix + name;

    // The highlighters of code find the language there.
    private static string? CleanClass(HtmlElement element, string value)
    {
        if (!element.LocalName.Equals("code", StringComparison.OrdinalIgnoreCase))
            return null;
        return element.ClassList.FirstOrDefault(one => one.StartsWith("language-", StringComparison.Ordinal));
    }

    private string? CleanStyle(string style)
    {
        var kept = new StringBuilder();
        foreach (string declaration in style.Split(';'))
        {
            int colon = declaration.IndexOf(':', StringComparison.Ordinal);
            if (colon < 0)
                continue;
            string name = declaration[..colon].Trim();
            string value = declaration[(colon + 1)..].Trim();
            if (!_styles.Contains(name) || !IsName(name) || value.Length == 0 || !IsPlainStyle(value))
                continue;
            kept.Append(kept.Length == 0 ? "" : "; ").Append(name).Append(": ").Append(value);
        }

        return kept.Length == 0 ? null : kept.ToString();
    }

    // No quotes, escapes or comments, and no functions but those of colours.
    private static bool IsPlainStyle(ReadOnlySpan<char> value)
    {
        if (value.ContainsAnyExcept(s_styleLetters))
            return false;
        for (int open = value.IndexOf('('); open >= 0; open = value.IndexOf('('))
        {
            int start = open;
            while (start > 0 && (char.IsAsciiLetterOrDigit(value[start - 1]) || value[start - 1] == '-'))
                start--;
            ReadOnlySpan<char> function = value[start..open];
            if (
                !function.Equals("rgb", StringComparison.OrdinalIgnoreCase)
                && !function.Equals("rgba", StringComparison.OrdinalIgnoreCase)
                && !function.Equals("hsl", StringComparison.OrdinalIgnoreCase)
                && !function.Equals("hsla", StringComparison.OrdinalIgnoreCase)
            )
                return false;
            value = value[(open + 1)..];
        }

        return true;
    }

    private static void Escape(ReadOnlySpan<char> text, StringBuilder output)
    {
        while (text.IndexOfAny(s_escaped) is >= 0 and var at)
        {
            output
                .Append(text[..at])
                .Append(
                    text[at] switch
                    {
                        '&' => "&amp;",
                        '<' => "&lt;",
                        '>' => "&gt;",
                        '"' => "&quot;",
                        _ => "&nbsp;",
                    }
                );
            text = text[(at + 1)..];
        }

        output.Append(text);
    }
}
