// Ported from cmark 0.31.2 (utf8.c, cmark_ctype.c, houdini_html_u.c, references.c), BSD-2-Clause License,
// Copyright (c) 2014 John MacFarlane.

using System.Globalization;
using System.Text;
using Darkraise.Text.Html;

namespace Darkraise.Documents.Markdown.Parsing;

/// <summary>What Markdown takes for spaces and punctuation, and the characters that HTML and backslashes stand for.</summary>
internal static class Characters
{
    private const int LongestEntity = 32;

    internal static bool IsSpace(char c) => c is ' ' or (>= '\t' and <= '\r');

    internal static bool IsSpaceOrTab(char c) => c is ' ' or '\t';

    internal static bool IsPunctuation(char c) => char.IsAscii(c) && (char.IsPunctuation(c) || char.IsSymbol(c));

    /// <summary>Whether a character is a space of any script; nothing counts as one.</summary>
    internal static bool IsSpace(Rune? character) =>
        character is not { } rune
        || rune.Value is '\t' or '\n' or '\f' or '\r'
        || Rune.GetUnicodeCategory(rune) is UnicodeCategory.SpaceSeparator;

    internal static bool IsPunctuationOrSymbol(Rune? character) =>
        character is { } rune && (Rune.IsPunctuation(rune) || Rune.IsSymbol(rune));

    /// <summary>The character that ends before a place; null at the start.</summary>
    internal static Rune? Before(string text, int place) =>
        place > 0 && Rune.DecodeLastFromUtf16(text.AsSpan(0, place), out Rune rune, out _) is System.Buffers.OperationStatus.Done
            ? rune
            : null;

    /// <summary>The character at a place; null at the end.</summary>
    internal static Rune? At(string text, int place) =>
        Rune.DecodeFromUtf16(text.AsSpan(place), out Rune rune, out _) is System.Buffers.OperationStatus.Done ? rune : null;

    /// <summary>
    /// What an ampersand stands for, without the ampersand itself.
    /// </summary>
    /// <param name="text">What follows it.</param>
    /// <param name="length">The characters it takes; 0 when it is just an ampersand.</param>
    /// <returns>The characters.</returns>
    internal static string ReadEntity(ReadOnlySpan<char> text, out int length)
    {
        length = 0;
        int end = text[..Math.Min(text.Length, LongestEntity)].IndexOf(';');
        if (end < 2)
            return "";
        ReadOnlySpan<char> name = text[..end];
        if (name[0] != '#')
        {
            if (!HtmlConstants.NamedEntities.TryGetValue(name.ToString(), out string? value))
                return "";
            length = end + 1;
            return value;
        }

        bool isHex = name[1] is 'x' or 'X';
        ReadOnlySpan<char> digits = name[(isHex ? 2 : 1)..];
        if (digits.Length > (isHex ? 6 : 7) || !int.TryParse(digits, Style(isHex), CultureInfo.InvariantCulture, out int code))
            return "";
        length = end + 1;
        return (code != 0 && Rune.TryCreate(code, out Rune rune) ? rune : Rune.ReplacementChar).ToString();
    }

    private static NumberStyles Style(bool isHex) => isHex ? NumberStyles.AllowHexSpecifier : NumberStyles.None;

    /// <summary>Puts characters in the place of the entities that stand for them.</summary>
    internal static string Unescape(ReadOnlySpan<char> text)
    {
        int at = text.IndexOf('&');
        if (at < 0)
            return text.ToString();
        var result = new StringBuilder(text.Length);
        while (at >= 0)
        {
            result.Append(text[..at]);
            text = text[(at + 1)..];
            string value = ReadEntity(text, out int length);
            result.Append(length == 0 ? "&" : value);
            text = text[length..];
            at = text.IndexOf('&');
        }

        return result.Append(text).ToString();
    }

    /// <summary>The same, and takes the backslashes away that stand before punctuation.</summary>
    internal static string UnescapeAll(ReadOnlySpan<char> text)
    {
        string plain = Unescape(text);
        if (!plain.Contains('\\', StringComparison.Ordinal))
            return plain;
        var result = new StringBuilder(plain.Length);
        for (int i = 0; i < plain.Length; i++)
        {
            if (plain[i] == '\\' && i + 1 < plain.Length && IsPunctuation(plain[i + 1]))
                i++;
            result.Append(plain[i]);
        }

        return result.ToString();
    }

    /// <summary>The form in which the labels of references are compared: no case, and one space for any number of them.</summary>
    internal static string Fold(ReadOnlySpan<char> label)
    {
        var result = new StringBuilder(label.Length);
        bool isAfterSpace = false;
        foreach (Rune rune in label.Trim(" \t\n\v\f\r").EnumerateRunes())
        {
            if (rune.IsBmp && IsSpace((char)rune.Value))
            {
                if (!isAfterSpace)
                    result.Append(' ');
                isAfterSpace = true;
                continue;
            }

            isAfterSpace = false;
            if (CaseFolding.Expand(rune.Value) is { } several)
                result.Append(several);
            else if (rune.Value is 0x131)
                result.Append(rune);
            else
                result.Append(Rune.ToLowerInvariant(Rune.ToUpperInvariant(rune)));
        }

        return result.ToString();
    }
}
