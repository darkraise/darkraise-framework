// Ported from cmark 0.31.2 (html.c, houdini_href_e.c) and cmark-gfm 0.29.0.gfm.13 (table.c, tasklist.c), BSD-2-Clause
// License, Copyright (c) 2014 John MacFarlane, Copyright (c) 2017 GitHub, Inc.

using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Documents.Markdown.Parsing;

namespace Darkraise.Documents.Markdown.Rendering;

/// <summary>Writes a document as HTML.</summary>
/// <param name="rawHtml">What becomes of HTML in the document. To sanitize the result is left to the caller.</param>
/// <param name="breaksLines">Whether the ends of the source's lines break lines.</param>
/// <param name="cleanAddress">Gives the address to write for that of a link or, when it says so, a picture; null for none.</param>
internal sealed partial class HtmlRenderer(MarkdownRawHtml rawHtml, bool breaksLines, Func<string, bool, string?> cleanAddress)
{
    private static readonly SearchValues<char> s_escaped = SearchValues.Create("&<>\"");
    private static readonly SearchValues<char> s_spaces = SearchValues.Create(" \t\n\v\f\r");

    private readonly StringBuilder _html = new();

    internal string Render(MarkdownNode root)
    {
        MarkdownNode node = root;
        while (true)
        {
            Enter(node);
            // The parts of a picture are the text in its place.
            if (node.FirstChild is { } first && node.Kind is not MarkdownNodeKind.Image)
            {
                node = first;
                continue;
            }

            while (true)
            {
                Leave(node);
                if (node == root)
                    return _html.ToString();
                if (node.Next is { } next)
                {
                    node = next;
                    break;
                }

                node = node.Parent!;
            }
        }
    }

    private void Enter(MarkdownNode node)
    {
        switch (node.Kind)
        {
            case MarkdownNodeKind.Quote:
                Block("<blockquote>\n");
                break;
            case MarkdownNodeKind.List when !node.IsOrdered:
                Block("<ul>\n");
                break;
            case MarkdownNodeKind.List:
                Block(node.Start == 1 ? "<ol>\n" : string.Create(CultureInfo.InvariantCulture, $"<ol start=\"{node.Start}\">\n"));
                break;
            case MarkdownNodeKind.ListItem:
                Block("<li>");
                if (node.IsChecked is { } isChecked)
                    _html
                        .Append("<input type=\"checkbox\" ")
                        .Append(isChecked ? "checked=\"\" " : "")
                        .Append("disabled=\"\" /> ");
                break;
            case MarkdownNodeKind.CodeBlock:
                WriteCode(node);
                break;
            case MarkdownNodeKind.HtmlBlock when rawHtml is not MarkdownRawHtml.Omit:
                BeginLine();
                WriteHtml(node.Text);
                BeginLine();
                break;
            case MarkdownNodeKind.Paragraph when !IsInTightList(node):
                Block("<p>");
                break;
            case MarkdownNodeKind.Heading:
                Block("<h").Append((char)('0' + node.Level)).Append('>');
                break;
            case MarkdownNodeKind.Rule:
                Block("<hr />\n");
                break;
            case MarkdownNodeKind.Table:
                Block("<table>");
                break;
            case MarkdownNodeKind.TableRow:
                Block(
                    node.IsHeader ? "<thead>\n<tr>"
                    : node.Previous is { IsHeader: true } ? "<tbody>\n<tr>"
                    : "<tr>"
                );
                break;
            case MarkdownNodeKind.TableCell:
                Block(node.IsHeader ? "<th" : "<td")
                    .Append(
                        node.Alignment switch
                        {
                            MarkdownAlignment.Left => " align=\"left\">",
                            MarkdownAlignment.Center => " align=\"center\">",
                            MarkdownAlignment.Right => " align=\"right\">",
                            _ => ">",
                        }
                    );
                break;
            case MarkdownNodeKind.Text:
                Escape(node.Text);
                break;
            case MarkdownNodeKind.LineBreak:
                _html.Append("<br />\n");
                break;
            case MarkdownNodeKind.SoftBreak:
                _html.Append(breaksLines ? "<br />\n" : "\n");
                break;
            case MarkdownNodeKind.Code:
                _html.Append("<code>");
                Escape(node.Text);
                _html.Append("</code>");
                break;
            case MarkdownNodeKind.Html when rawHtml is not MarkdownRawHtml.Omit:
                WriteHtml(node.Text);
                break;
            case MarkdownNodeKind.Emphasis:
                _html.Append("<em>");
                break;
            case MarkdownNodeKind.Strong:
                _html.Append("<strong>");
                break;
            case MarkdownNodeKind.Strikethrough:
                _html.Append("<del>");
                break;
            case MarkdownNodeKind.Link:
                _html.Append("<a");
                WriteAddress(" href", node);
                WriteTitle(node);
                _html.Append('>');
                break;
            case MarkdownNodeKind.Image:
                _html.Append("<img");
                WriteAddress(" src", node);
                _html.Append(" alt=\"");
                WritePlain(node);
                _html.Append('"');
                WriteTitle(node);
                _html.Append(" />");
                break;
        }
    }

    private void Leave(MarkdownNode node)
    {
        switch (node.Kind)
        {
            case MarkdownNodeKind.Quote:
                Block("</blockquote>\n");
                break;
            case MarkdownNodeKind.List:
                _html.Append(node.IsOrdered ? "</ol>\n" : "</ul>\n");
                break;
            case MarkdownNodeKind.ListItem:
                _html.Append("</li>\n");
                break;
            case MarkdownNodeKind.Paragraph when !IsInTightList(node):
                _html.Append("</p>\n");
                break;
            case MarkdownNodeKind.Heading:
                _html.Append("</h").Append((char)('0' + node.Level)).Append(">\n");
                break;
            case MarkdownNodeKind.Table:
                Block(node.FirstChild != node.LastChild ? "</tbody>\n</table>\n" : "</table>\n");
                break;
            case MarkdownNodeKind.TableRow:
                Block(node.IsHeader ? "</tr>\n</thead>" : "</tr>");
                break;
            case MarkdownNodeKind.TableCell:
                _html.Append(node.IsHeader ? "</th>" : "</td>");
                break;
            case MarkdownNodeKind.Emphasis:
                _html.Append("</em>");
                break;
            case MarkdownNodeKind.Strong:
                _html.Append("</strong>");
                break;
            case MarkdownNodeKind.Strikethrough:
                _html.Append("</del>");
                break;
            case MarkdownNodeKind.Link:
                _html.Append("</a>");
                break;
        }
    }

    private static bool IsInTightList(MarkdownNode paragraph) =>
        paragraph.Parent?.Parent is { Kind: MarkdownNodeKind.List, IsTight: true };

    private void BeginLine()
    {
        if (_html.Length > 0 && _html[^1] != '\n')
            _html.Append('\n');
    }

    private StringBuilder Block(string tag)
    {
        BeginLine();
        return _html.Append(tag);
    }

    // The tags that make a browser read all that follows as their text are text here, or the rest of the document would be
    // lost with them.
    private void WriteHtml(string html) =>
        _html.Append(rawHtml is MarkdownRawHtml.Sanitize ? TextTag().Replace(html, "&lt;") : html);

    [GeneratedRegex(
        @"<(?=/?(?:title|textarea|style|xmp|iframe|noembed|noframes|script|plaintext)(?:[\s/>]|$))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex TextTag();

    private void WriteCode(MarkdownNode node)
    {
        if (node.Info is { } info)
        {
            int length = info.AsSpan().IndexOfAny(s_spaces);
            ReadOnlySpan<char> language = length < 0 ? info : info.AsSpan(0, length);
            Block("<pre><code class=\"").Append(language.StartsWith("language-") ? "" : "language-");
            Escape(language);
            _html.Append("\">");
        }
        else
        {
            Block("<pre><code>");
        }

        Escape(node.Text);
        _html.Append("</code></pre>\n");
    }

    private void WriteAddress(string attribute, MarkdownNode node)
    {
        if (cleanAddress(node.Target, node.Kind is MarkdownNodeKind.Image) is not { } address)
            return;
        _html.Append(attribute).Append("=\"");
        Span<byte> bytes = stackalloc byte[4];
        foreach (Rune rune in address.EnumerateRunes())
        {
            if (rune.IsAscii && (char.IsAsciiLetterOrDigit((char)rune.Value) || "-_.+!*(),%#@?=;:/$~".Contains((char)rune.Value)))
                _html.Append((char)rune.Value);
            else if (rune.Value == '&')
                _html.Append("&amp;");
            else if (rune.Value == '\'')
                _html.Append("&#x27;");
            else
                foreach (byte value in bytes[..rune.EncodeToUtf8(bytes)])
                    _html.Append(CultureInfo.InvariantCulture, $"%{value:X2}");
        }

        _html.Append('"');
    }

    private void WriteTitle(MarkdownNode node)
    {
        if (node.Title is null)
            return;
        _html.Append(" title=\"");
        Escape(node.Title);
        _html.Append('"');
    }

    private void WritePlain(MarkdownNode root)
    {
        for (MarkdownNode? node = root.FirstChild; node is not null; node = node.NextWithin(root))
        {
            if (
                node.Kind is MarkdownNodeKind.Text or MarkdownNodeKind.Code
                || (node.Kind is MarkdownNodeKind.Html && rawHtml is not MarkdownRawHtml.Omit)
            )
                Escape(node.Text);
            else if (node.Kind is MarkdownNodeKind.LineBreak or MarkdownNodeKind.SoftBreak)
                _html.Append(' ');
        }
    }

    private void Escape(ReadOnlySpan<char> text)
    {
        while (text.IndexOfAny(s_escaped) is >= 0 and var at)
        {
            _html
                .Append(text[..at])
                .Append(
                    text[at] switch
                    {
                        '&' => "&amp;",
                        '<' => "&lt;",
                        '>' => "&gt;",
                        _ => "&quot;",
                    }
                );
            text = text[(at + 1)..];
        }

        _html.Append(text);
    }
}
