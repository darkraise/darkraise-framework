// Ported from cmark 0.31.2 (scanners.re), BSD-2-Clause License, Copyright (c) 2014 John MacFarlane.

using System.Buffers;
using System.Collections.Frozen;

namespace Darkraise.Documents.Markdown.Parsing;

/// <summary>
/// Finds the marks of Markdown at the start of some text. Each method gives the length of what it found, and 0 for nothing.
/// The end of the text of a line counts as its line break.
/// </summary>
internal static class Scanner
{
    private static readonly FrozenSet<string> s_blocks = (
        "address article aside base basefont blockquote body caption center col colgroup dd details dialog dir div dl dt "
        + "fieldset figcaption figure footer form frame frameset h1 h2 h3 h4 h5 h6 head header hr html iframe legend li link "
        + "main menu menuitem nav noframes ol optgroup option p param search section summary table tbody td tfoot th thead "
        + "title tr track ul"
    )
        .Split(' ')
        .ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> s_blockNames = s_blocks.GetAlternateLookup<
        ReadOnlySpan<char>
    >();

    private static readonly SearchValues<char> s_unquotedEnds = SearchValues.Create(" \t\r\n\v\f\"'=<>`");

    private static readonly SearchValues<char> s_mailLetters = SearchValues.Create(
        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789.!#$%&'*+/=?^_`{|}~-"
    );

    internal static int Spaces(ReadOnlySpan<char> text)
    {
        int length = 0;
        while (length < text.Length && Characters.IsSpace(text[length]))
            length++;
        return length;
    }

    /// <summary>The marks of a heading, with the spaces after them; the line break counts when nothing follows.</summary>
    internal static int HeadingStart(ReadOnlySpan<char> line)
    {
        int marks = Run(line, '#');
        if (marks is 0 or > 6)
            return 0;
        if (marks == line.Length)
            return marks + 1;
        int spaces = SpacesAndTabs(line[marks..]);
        return spaces == 0 ? 0 : marks + spaces;
    }

    /// <summary>The level of the heading that a line under a paragraph makes of it.</summary>
    internal static int HeadingLine(ReadOnlySpan<char> line)
    {
        if (line.IsEmpty || line[0] is not ('=' or '-'))
            return 0;
        int marks = Run(line, line[0]);
        return marks + SpacesAndTabs(line[marks..]) == line.Length ? (line[0] == '=' ? 1 : 2) : 0;
    }

    internal static int FenceStart(ReadOnlySpan<char> line)
    {
        if (line.IsEmpty || line[0] is not ('`' or '~'))
            return 0;
        int marks = Run(line, line[0]);
        return marks < 3 || (line[0] == '`' && line[marks..].Contains('`')) ? 0 : marks;
    }

    internal static int FenceEnd(ReadOnlySpan<char> line)
    {
        if (line.IsEmpty || line[0] is not ('`' or '~'))
            return 0;
        int marks = Run(line, line[0]);
        return marks >= 3 && marks + SpacesAndTabs(line[marks..]) == line.Length ? marks : 0;
    }

    /// <summary>The kind of HTML block, from 1 to 6, that a line begins.</summary>
    internal static int HtmlBlockStart(ReadOnlySpan<char> line)
    {
        if (line.Length < 2 || line[0] != '<')
            return 0;
        line = line[1..];
        if (line.StartsWith("!--"))
            return 2;
        if (line[0] == '?')
            return 3;
        if (line[0] == '!' && line.Length > 1 && char.IsAsciiLetter(line[1]))
            return 4;
        if (line.StartsWith("![CDATA[", StringComparison.OrdinalIgnoreCase))
            return 5;
        bool isEnd = line[0] == '/';
        if (isEnd)
            line = line[1..];
        ReadOnlySpan<char> name = line[..Name(line)];
        ReadOnlySpan<char> rest = line[name.Length..];
        bool isOver = rest.IsEmpty || Characters.IsSpace(rest[0]) || rest[0] == '>';
        if (!isEnd && isOver && IsRawText(name))
            return 1;
        return (isOver || rest.StartsWith("/>")) && s_blockNames.Contains(name) ? 6 : 0;
    }

    /// <summary>Whether a line is one HTML tag, which begins a block of kind 7.</summary>
    internal static bool IsHtmlTagLine(ReadOnlySpan<char> line)
    {
        if (line.IsEmpty || line[0] != '<')
            return false;
        int length = HtmlTag(line[1..]);
        return length > 0 && line[(1 + length)..].Trim(" \t\n\f").IsEmpty;
    }

    /// <summary>Whether a line ends an HTML block of a kind.</summary>
    internal static bool IsHtmlBlockEnd(ReadOnlySpan<char> line, int kind) =>
        kind switch
        {
            1 => HasRawTextEnd(line),
            2 => line.Contains("-->", StringComparison.Ordinal),
            3 => line.Contains("?>", StringComparison.Ordinal),
            4 => line.Contains('>'),
            5 => line.Contains("]]>", StringComparison.Ordinal),
            _ => false,
        };

    /// <summary>An opening or closing tag after its first bracket.</summary>
    internal static int HtmlTag(ReadOnlySpan<char> text)
    {
        int at = 0;
        bool isEnd = !text.IsEmpty && text[0] == '/';
        if (isEnd)
            at++;
        int name = Name(text[at..]);
        if (name == 0)
            return 0;
        at += name;
        while (true)
        {
            int spaces = Spaces(text[at..]);
            at += spaces;
            if (at == text.Length)
                return 0;
            if (text[at] == '>')
                return at + 1;
            if (isEnd)
                return 0;
            if (text[at] == '/')
                return at + 1 < text.Length && text[at + 1] == '>' ? at + 2 : 0;
            int attribute = spaces == 0 ? 0 : Attribute(text[at..]);
            if (attribute == 0)
                return 0;
            at += attribute;
        }
    }

    /// <summary>A link's title with its quotes or brackets.</summary>
    internal static int LinkTitle(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty || text[0] is not ('"' or '\'' or '('))
            return 0;
        char end = text[0] == '(' ? ')' : text[0];
        for (int i = 1; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length && Characters.IsPunctuation(text[i + 1]))
                i++;
            else if (text[i] == end)
                return i + 1;
            else if (text[i] == '(' && end == ')')
                return 0;
        }

        return 0;
    }

    /// <summary>An address up to its closing bracket.</summary>
    internal static int BracketedAddress(ReadOnlySpan<char> text)
    {
        int at = 0;
        while (at < text.Length && at <= 32 && (char.IsAsciiLetterOrDigit(text[at]) || text[at] is '.' or '+' or '-'))
            at++;
        if (at is < 2 or > 32 || at == text.Length || text[at] != ':' || !char.IsAsciiLetter(text[0]))
            return 0;
        for (at++; at < text.Length && text[at] is > ' ' and not '<'; at++)
        {
            if (text[at] == '>')
                return at + 1;
        }

        return 0;
    }

    /// <summary>A mail address up to its closing bracket.</summary>
    internal static int BracketedMail(ReadOnlySpan<char> text)
    {
        int at = text.IndexOfAnyExcept(s_mailLetters);
        if (at <= 0 || text[at] != '@')
            return 0;
        while (true)
        {
            int start = ++at;
            while (at < text.Length && (char.IsAsciiLetterOrDigit(text[at]) || text[at] == '-'))
                at++;
            if (at - start is 0 or > 63 || text[start] == '-' || text[at - 1] == '-' || at == text.Length)
                return 0;
            if (text[at] == '>')
                return at + 1;
            if (text[at] != '.')
                return 0;
        }
    }

    private static int Attribute(ReadOnlySpan<char> text)
    {
        if (!char.IsAsciiLetter(text[0]) && text[0] is not ('_' or ':'))
            return 0;
        int at = 1;
        while (at < text.Length && (char.IsAsciiLetterOrDigit(text[at]) || text[at] is ':' or '.' or '_' or '-'))
            at++;
        int end = at;
        at += Spaces(text[at..]);
        if (at == text.Length || text[at] != '=')
            return end;
        at++;
        at += Spaces(text[at..]);
        if (at == text.Length)
            return 0;
        int length;
        if (text[at] is '"' or '\'')
        {
            length = text[(at + 1)..].IndexOf(text[at]);
            return length < 0 ? 0 : at + length + 2;
        }

        length = text[at..].IndexOfAny(s_unquotedEnds);
        return length switch
        {
            < 0 => text.Length,
            0 => 0,
            _ => at + length,
        };
    }

    private static int Name(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty || !char.IsAsciiLetter(text[0]))
            return 0;
        int length = 1;
        while (length < text.Length && (char.IsAsciiLetterOrDigit(text[length]) || text[length] == '-'))
            length++;
        return length;
    }

    private static bool IsRawText(ReadOnlySpan<char> name) =>
        name.Equals("script", StringComparison.OrdinalIgnoreCase)
        || name.Equals("pre", StringComparison.OrdinalIgnoreCase)
        || name.Equals("textarea", StringComparison.OrdinalIgnoreCase)
        || name.Equals("style", StringComparison.OrdinalIgnoreCase);

    private static bool HasRawTextEnd(ReadOnlySpan<char> line)
    {
        for (int at = line.IndexOf("</"); at >= 0; at = line.IndexOf("</"))
        {
            line = line[(at + 2)..];
            int name = Name(line);
            if (name < line.Length && line[name] == '>' && IsRawText(line[..name]))
                return true;
        }

        return false;
    }

    private static int Run(ReadOnlySpan<char> text, char mark)
    {
        int length = text.IndexOfAnyExcept(mark);
        return length < 0 ? text.Length : length;
    }

    private static int SpacesAndTabs(ReadOnlySpan<char> text)
    {
        int length = text.IndexOfAnyExcept(' ', '\t');
        return length < 0 ? text.Length : length;
    }
}
