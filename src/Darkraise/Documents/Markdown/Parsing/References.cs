// Ported from cmark 0.31.2 (references.c, inlines.c), BSD-2-Clause License, Copyright (c) 2014 John MacFarlane.

namespace Darkraise.Documents.Markdown.Parsing;

/// <summary>Where the names in a document lead, which are defined anywhere in it.</summary>
/// <param name="textLength">The length of the document.</param>
internal sealed class References(int textLength)
{
    private const int MaxLabel = 1000;
    private const int MaxParentheses = 32;

    private readonly Dictionary<string, (string Target, string? Title)> _references = new(StringComparer.Ordinal);

    // A long target that a short file names often would become a very long document.
    private long _left = Math.Max(textLength, 100_000);

    /// <summary>Reads a definition.</summary>
    /// <param name="text">The text of a paragraph, whose last line ends with a line break.</param>
    /// <param name="at">Where its first bracket is.</param>
    /// <returns>Where the next line begins; 0 when it is not a definition.</returns>
    internal int ReadDefinition(string text, int at)
    {
        if (!ReadLabel(text, ref at, out ReadOnlySpan<char> label) || label.IsEmpty || at == text.Length || text[at] != ':')
            return 0;
        at = SkipToText(text, at + 1);
        if (!ReadTarget(text, ref at, out ReadOnlySpan<char> target))
            return 0;
        int end = at;
        at = SkipToText(text, at);
        int length = at == end ? 0 : Scanner.LinkTitle(text.AsSpan(at));
        ReadOnlySpan<char> title = text.AsSpan(at, length);
        int next = NextLine(text, at + length);
        if (length == 0 || next == 0)
        {
            title = default;
            next = NextLine(text, end);
        }

        if (next > 0)
            _references.TryAdd(Characters.Fold(label), (CleanTarget(target), CleanTitle(title)));
        return next;
    }

    /// <summary>Finds what a name stands for.</summary>
    internal (string Target, string? Title)? Find(ReadOnlySpan<char> label)
    {
        if (
            _references.Count == 0
            || label.IsEmpty
            || label.Length > MaxLabel
            || !_references.TryGetValue(Characters.Fold(label), out (string Target, string? Title) found)
        )
            return null;
        int length = found.Target.Length + (found.Title?.Length ?? 0);
        if (length > _left)
            return null;
        _left -= length;
        return found;
    }

    /// <summary>Reads a name in brackets.</summary>
    internal static bool ReadLabel(string text, ref int at, out ReadOnlySpan<char> label)
    {
        label = default;
        if (at == text.Length || text[at] != '[')
            return false;
        int start = at + 1;
        int limit = Math.Min(text.Length, start + MaxLabel + 1);
        for (int i = start; i < limit; i++)
        {
            char c = text[i];
            if (c == '[')
                return false;
            if (c == ']')
            {
                label = text.AsSpan(start, i - start).Trim(" \t\n\v\f\r");
                at = i + 1;
                return true;
            }

            if (c == '\\' && i + 1 < text.Length && Characters.IsPunctuation(text[i + 1]))
                i++;
        }

        return false;
    }

    /// <summary>Reads where a link leads, in angle brackets or without; something has to follow it.</summary>
    internal static bool ReadTarget(string text, ref int at, out ReadOnlySpan<char> target)
    {
        target = default;
        int i = at;
        if (i < text.Length && text[i] == '<')
        {
            for (i++; i < text.Length && text[i] != '>'; i++)
            {
                if (text[i] is '\n' or '<')
                    return false;
                if (text[i] == '\\' && i + 1 < text.Length && Characters.IsPunctuation(text[i + 1]))
                    i++;
            }

            if (i + 1 >= text.Length)
                return false;
            target = text.AsSpan(at + 1, i - at - 1);
            at = i + 1;
            return true;
        }

        int open = 0;
        for (; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\\' && i + 1 < text.Length && Characters.IsPunctuation(text[i + 1]))
            {
                i++;
            }
            else if (c == '(')
            {
                if (++open > MaxParentheses)
                    return false;
            }
            else if (c == ')')
            {
                if (open-- == 0)
                {
                    open = 0;
                    break;
                }
            }
            else if (Characters.IsSpace(c))
            {
                if (i == at)
                    return false;
                break;
            }
        }

        if (i >= text.Length || open != 0)
            return false;
        target = text.AsSpan(at, i - at);
        at = i;
        return true;
    }

    internal static string CleanTarget(ReadOnlySpan<char> target) => Characters.UnescapeAll(target.Trim(" \t\n\v\f\r"));

    /// <param name="title">The title with its quotes or brackets.</param>
    internal static string? CleanTitle(ReadOnlySpan<char> title) =>
        title.Length <= 2 ? null : Characters.UnescapeAll(title[1..^1]);

    // Goes over spaces and one line break.
    private static int SkipToText(string text, int at)
    {
        at = SkipSpaces(text, at);
        return at < text.Length && text[at] == '\n' ? SkipSpaces(text, at + 1) : at;
    }

    private static int SkipSpaces(string text, int at)
    {
        while (at < text.Length && Characters.IsSpaceOrTab(text[at]))
            at++;
        return at;
    }

    // Nothing but spaces may follow a definition in its line.
    private static int NextLine(string text, int at)
    {
        at = SkipSpaces(text, at);
        return at == text.Length ? at
            : text[at] == '\n' ? at + 1
            : 0;
    }
}
