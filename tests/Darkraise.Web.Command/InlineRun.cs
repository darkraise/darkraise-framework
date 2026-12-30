using System.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Command;

// What a text stands in, outermost first as it is written.
internal readonly record struct InlineMarks(HtmlElement? Link, bool IsStrong, bool IsEmphasis, bool IsStruck, bool IsCode);

// The text of one block's lines, its white space collapsed as CSS has it, with what each part stands in.
internal sealed class InlineRun
{
    private const int Levels = 4;

    private readonly List<(StringBuilder Text, InlineMarks Marks, bool IsMarkup)> _parts = [];

    // Whether a collapsible space here would show nothing: at the start, after another one and after a line end.
    private bool _isAfterSpace = true;

    internal void Add(string text, bool collapses, bool keepsNewlines, InlineMarks marks)
    {
        StringBuilder part = PartOf(marks);
        foreach (char c in text)
        {
            if (c == '\n' && keepsNewlines)
            {
                part.Append('\n');
                _isAfterSpace = true;
            }
            else if (collapses && (c is ' ' or '\t' or '\n' or '\r' or '\f'))
            {
                if (!_isAfterSpace)
                    part.Append(' ');
                _isAfterSpace = true;
            }
            // Places a word may break at, which show nothing.
            else if (c is not ('\u200B' or '\u00AD'))
            {
                part.Append(c);
                _isAfterSpace = false;
            }
        }
    }

    internal void AddMarkup(string markup, InlineMarks marks)
    {
        _parts.Add((new StringBuilder(markup), marks with { IsCode = false }, true));
        _isAfterSpace = false;
    }

    private StringBuilder PartOf(InlineMarks marks)
    {
        if (_parts.Count > 0 && _parts[^1] is { IsMarkup: false } last && last.Marks == marks)
            return last.Text;
        var text = new StringBuilder();
        _parts.Add((text, marks, false));
        return text;
    }

    // The run's text, which is then empty: without the white space at its ends, and a line end where a line is broken.
    // It ends once it is longer than there is room for: a link's address stands behind every part of it that another one cuts.
    internal string Take(bool markdown, bool startsLine, int room)
    {
        var text = new StringBuilder();
        InlineMarks open = default;
        var space = new StringBuilder();
        foreach ((StringBuilder part, InlineMarks marks, bool isMarkup) in _parts)
        {
            if (text.Length > room)
                break;
            string shown = part.ToString();
            string body = shown.Trim(' ', '\n');
            if (body.Length == 0)
            {
                space.Append(part);
                continue;
            }
            int from = shown.IndexOf(body[0], StringComparison.Ordinal);
            space.Append(shown, 0, from);
            // White space goes outside the marks: ** bold** is no bold text.
            int common = markdown ? Common(open, marks) : Levels;
            if (markdown)
                Close(text, open, common);
            if (text.Length > 0)
                text.Append(space);
            if (markdown)
            {
                // An exclamation mark in front of a link would make it an image.
                if (common == 0 && marks.Link is not null && text.Length > 0 && text[^1] == '!')
                    text.Insert(text.Length - 1, '\\');
                Open(text, marks, common);
            }
            text.Append(
                !markdown || isMarkup ? body
                : marks.IsCode ? Code(body)
                : Escaped(body, startsLine && (text.Length == 0 || text[^1] == '\n'))
            );
            space.Clear().Append(shown, from + body.Length, shown.Length - from - body.Length);
            open = marks;
        }
        if (markdown)
            Close(text, open, 0);
        _parts.Clear();
        _isAfterSpace = true;
        return text.ToString();
    }

    private static int Common(InlineMarks a, InlineMarks b) =>
        !ReferenceEquals(a.Link, b.Link) ? 0
        : a.IsStrong != b.IsStrong ? 1
        : a.IsEmphasis != b.IsEmphasis ? 2
        : a.IsStruck != b.IsStruck ? 3
        : Levels;

    private static void Open(StringBuilder text, InlineMarks marks, int from)
    {
        if (from <= 0 && marks.Link is not null)
            text.Append('[');
        if (from <= 1 && marks.IsStrong)
            text.Append("**");
        if (from <= 2 && marks.IsEmphasis)
            text.Append('*');
        if (from <= 3 && marks.IsStruck)
            text.Append("~~");
    }

    private static void Close(StringBuilder text, InlineMarks marks, int to)
    {
        if (to <= 3 && marks.IsStruck)
            text.Append("~~");
        if (to <= 2 && marks.IsEmphasis)
            text.Append('*');
        if (to <= 1 && marks.IsStrong)
            text.Append("**");
        if (to <= 0 && marks.Link is { } link)
            text.Append("](").Append(Address(link.GetAttributeValue("href") ?? "")).Append(')');
    }

    private static string Code(string text)
    {
        var fence = new string('`', LongestTicks(text) + 1);
        string pad = text.StartsWith('`') || text.EndsWith('`') ? " " : "";
        return fence + pad + text + pad + fence;
    }

    internal static int LongestTicks(string text)
    {
        int longest = 0;
        int run = 0;
        foreach (char c in text)
            longest = Math.Max(longest, run = c == '`' ? run + 1 : 0);
        return longest;
    }

    // An address as a link's destination holds it; the data in one is left out.
    internal static string Address(string address)
    {
        address = address.Trim().ReplaceLineEndings("");
        if (address.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return "data:";
        return address.AsSpan().IndexOfAny(" ()<>") < 0
            ? address
            : address
                .Replace(" ", "%20", StringComparison.Ordinal)
                .Replace("(", "%28", StringComparison.Ordinal)
                .Replace(")", "%29", StringComparison.Ordinal)
                .Replace("<", "%3C", StringComparison.Ordinal)
                .Replace(">", "%3E", StringComparison.Ordinal);
    }

    internal static string Escaped(string text, bool startsLine = false)
    {
        var escaped = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            bool isFirst = i == 0 ? startsLine : startsLine && text[i - 1] == '\n';
            if (
                c is '\\' or '`' or '*' or '[' or ']' or '<'
                || c == '_' && !IsInWord(text, i)
                || c == '~' && i + 1 < text.Length && text[i + 1] == '~'
                || c == '&' && StartsReference(text.AsSpan(i + 1))
                || isFirst && StartsBlock(text, i)
            )
                escaped.Append('\\');
            else if (isFirst && NumberEnd(text, i) is { } end)
            {
                escaped.Append(text, i, end - i).Append('\\');
                i = end;
                c = text[i];
            }
            escaped.Append(c);
        }
        return escaped.ToString();
    }

    private static bool IsInWord(string text, int i) =>
        i > 0 && i + 1 < text.Length && char.IsLetterOrDigit(text[i - 1]) && char.IsLetterOrDigit(text[i + 1]);

    // Whether what follows an ampersand would make a character reference of it.
    private static bool StartsReference(ReadOnlySpan<char> text)
    {
        const int LongestName = 32;
        int end = 0;
        while (end < text.Length && end <= LongestName && (char.IsAsciiLetterOrDigit(text[end]) || end == 0 && text[end] == '#'))
            end++;
        return end > 0 && end < text.Length && text[end] == ';';
    }

    private static bool StartsBlock(string text, int i) =>
        text[i] switch
        {
            '#' or '>' or '|' or '=' => true,
            '-' or '+' => i + 1 == text.Length || text[i + 1] is ' ' or '-',
            _ => false,
        };

    // Where the point of a "1." or "1)" stands that would start a list.
    private static int? NumberEnd(string text, int i)
    {
        int end = i;
        while (end < text.Length && end - i < 10 && char.IsAsciiDigit(text[end]))
            end++;
        return end > i && end < text.Length && text[end] is '.' or ')' && (end + 1 == text.Length || text[end + 1] == ' ')
            ? end
            : null;
    }
}
