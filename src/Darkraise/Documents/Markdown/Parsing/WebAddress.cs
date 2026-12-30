// Ported from cmark-gfm 0.29.0.gfm.13 (autolink.c), BSD-2-Clause License, Copyright (c) 2017 GitHub, Inc.

using System.Buffers;
using System.Text;

namespace Darkraise.Documents.Markdown.Parsing;

/// <summary>Finds web and mail addresses that stand in text without brackets.</summary>
internal static class WebAddress
{
    // Names with more dots are taken with underscores, so that they are not looked at once more at each dot.
    private const int MostDots = 10;

    private static readonly SearchValues<char> s_ends = SearchValues.Create(" \t\n\v\f\r<");

    /// <summary>Finds where an address begins.</summary>
    /// <param name="text">The text.</param>
    /// <param name="at">A letter w or a colon.</param>
    /// <returns>Its place; negative when there is no address.</returns>
    internal static int FindStart(string text, int at)
    {
        ReadOnlySpan<char> rest = text.AsSpan(at);
        if (rest[0] == 'w')
        {
            return
                rest.StartsWith("www.")
                && (at == 0 || text[at - 1] is '*' or '_' or '~' or '(' || Characters.IsSpace(text[at - 1]))
                ? at
                : -1;
        }

        if (!rest.StartsWith("://") || !IsHostLetter(rest[3..]))
            return -1;
        int start = at;
        while (start > 0 && at - start < 6 && char.IsAsciiLetter(text[start - 1]))
            start--;
        ReadOnlySpan<char> scheme = text.AsSpan(start, at - start);
        return
            scheme.Equals("http", StringComparison.OrdinalIgnoreCase)
            || scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
            || scheme.Equals("ftp", StringComparison.OrdinalIgnoreCase)
            ? start
            : -1;
    }

    /// <summary>Finds where the address ends whose w or colon is at a place; 0 when it is none.</summary>
    internal static int FindEnd(string text, int at)
    {
        ReadOnlySpan<char> rest = text.AsSpan(at);
        int host = rest[0] == ':' ? 3 : 0;
        if (!IsHost(rest[host..], needsDot: host == 0))
            return 0;
        int length = rest.IndexOfAny(s_ends);
        length = CutEnd(rest, length < 0 ? rest.Length : length);
        return length <= host ? 0 : at + length;
    }

    /// <summary>Leaves out what ends a sentence rather than an address.</summary>
    internal static int CutEnd(ReadOnlySpan<char> text, int length)
    {
        int open = text[..length].Count('(');
        int closed = text[..length].Count(')');
        while (length > 0)
        {
            switch (text[length - 1])
            {
                case ')':
                    if (closed <= open)
                        return length;
                    closed--;
                    length--;
                    break;
                case '?' or '!' or '.' or ',' or ':' or '*' or '_' or '~' or '\'' or '"':
                    length--;
                    break;
                case ';':
                    int name = length - 2;
                    while (name > 0 && char.IsAsciiLetter(text[name]))
                        name--;
                    length = name >= 0 && name < length - 2 && text[name] == '&' ? name : length - 1;
                    break;
                default:
                    return length;
            }
        }

        return length;
    }

    // The last two parts of a host's name have no underscores.
    private static bool IsHost(ReadOnlySpan<char> text, bool needsDot)
    {
        int dots = 0,
            before = 0,
            underscores = 0;
        for (int i = 1; i < text.Length - 1; i++)
        {
            if (text[i] == '\\' && i < text.Length - 2)
                i++;
            if (text[i] == '_')
            {
                underscores++;
            }
            else if (text[i] == '.')
            {
                (before, underscores) = (underscores, 0);
                dots++;
            }
            else if (text[i] != '-' && !IsHostLetter(text[i..]))
            {
                break;
            }
        }

        return (before + underscores == 0 || dots > MostDots) && (!needsDot || dots > 0);
    }

    private static bool IsHostLetter(ReadOnlySpan<char> text)
    {
        if (Rune.DecodeFromUtf16(text, out Rune rune, out _) is not OperationStatus.Done)
            return text.Length > 1 && char.IsLowSurrogate(text[0]);
        return !Characters.IsSpace(rune)
            && !(rune.IsAscii ? Characters.IsPunctuation((char)rune.Value) : Rune.IsPunctuation(rune));
    }
}
