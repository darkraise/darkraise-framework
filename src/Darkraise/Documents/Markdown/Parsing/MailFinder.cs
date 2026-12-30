// Ported from cmark-gfm 0.29.0.gfm.13 (autolink.c), BSD-2-Clause License, Copyright (c) 2017 GitHub, Inc.

namespace Darkraise.Documents.Markdown.Parsing;

/// <summary>Makes links of the mail addresses in the text of a document.</summary>
internal static class MailFinder
{
    internal static void Link(MarkdownNode root)
    {
        for (MarkdownNode? node = root; node is not null; )
        {
            if (node.Kind is MarkdownNodeKind.Text && node.Text.Contains('@', StringComparison.Ordinal))
                node = Split(node);
            node = node.NextWithin(root, intoChildren: node.Kind is not MarkdownNodeKind.Link);
        }
    }

    /// <returns>The last part of the text.</returns>
    private static MarkdownNode Split(MarkdownNode node)
    {
        string text = node.Text;
        int start = 0,
            from = 0;
        while (from < text.Length && text.IndexOf('@', from) is >= 0 and var at)
        {
            (int first, bool hasScheme, bool isChat) = FindStart(text, from, at);
            if (first == at)
            {
                from = at + 1;
                continue;
            }

            int end = at + 1;
            bool hasDot = false;
            for (; end < text.Length; end++)
            {
                char c = text[end];
                if (c == '.' && end + 1 < text.Length && char.IsAsciiLetterOrDigit(text[end + 1]))
                    hasDot = true;
                else if (!char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_') && !(c == '/' && isChat))
                    break;
            }

            // Two of them are in no address, and the second one may be in the next.
            if (end < text.Length && text[end] == '@')
            {
                from = at + 1;
                continue;
            }

            if (!hasDot || !(char.IsAsciiLetter(text[end - 1]) || text[end - 1] == '.'))
            {
                from = end;
                continue;
            }

            end = at + WebAddress.CutEnd(text.AsSpan(at), end - at);
            string address = text[first..end];
            MarkdownNode link = InlineParser.CreateLink(hasScheme ? address : "mailto:" + address, address);
            node.InsertAfter(link);
            node.Text = text[start..first];
            var rest = new MarkdownNode(MarkdownNodeKind.Text, "");
            link.InsertAfter(rest);
            if (node.Text.Length == 0)
                node.Remove();
            node = rest;
            start = from = end;
        }

        node.Text = text[start..];
        if (node.Text.Length > 0 || node.Previous is not { } before)
            return node;
        node.Remove();
        return before;
    }

    private static (int First, bool HasScheme, bool IsChat) FindStart(string text, int from, int at)
    {
        (int first, bool hasScheme, bool isChat) = (at, false, false);
        for (; first > from; first--)
        {
            char c = text[first - 1];
            if (char.IsAsciiLetterOrDigit(c) || c is '.' or '+' or '-' or '_')
                continue;
            if (c != ':')
                break;
            if (HasScheme("mailto:"))
                hasScheme = true;
            else if (HasScheme("xmpp:"))
                hasScheme = isChat = true;
            else
                break;
        }

        return (first, hasScheme, isChat);

        bool HasScheme(string scheme)
        {
            int start = first - scheme.Length;
            return start >= from
                && text.AsSpan(start).StartsWith(scheme)
                && (start == from || !char.IsAsciiLetterOrDigit(text[start - 1]));
        }
    }
}
