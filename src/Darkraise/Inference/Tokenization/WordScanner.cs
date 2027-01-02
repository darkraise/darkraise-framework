using System.Text;
using Darkraise.Text.Unicode;

namespace Darkraise.Inference.Tokenization;

/// <summary>A word of a text, or a single character that is neither a part of one nor white space.</summary>
/// <param name="Start">Its first UTF-16 unit.</param>
/// <param name="End">The place behind its last one.</param>
internal readonly record struct TextWord(int Start, int End);

/// <summary>
/// Finds words as the pattern <c>\w+(?:'\w+)?|[^\w\s]</c> does, which the published GECToR models were trained with. Unlike
/// there a mark is a part of the word that it stands in, so a word with an accent that no single character has stays whole.
/// </summary>
internal static class WordScanner
{
    internal static List<TextWord> Scan(string text)
    {
        List<TextWord> words = [];
        for (int i = 0; i < text.Length; )
        {
            int start = i;
            bool isWord = IsWordCharacter(text, i, out int codePoint, out int length);
            i += length;
            if (isWord)
            {
                i = EndOfRun(text, i);
                if (i < text.Length && text[i] == '\'' && EndOfRun(text, i + 1) is var end && end > i + 1)
                    i = end;
            }
            else if (IsSpace(codePoint))
                continue;
            words.Add(new TextWord(start, i));
        }

        return words;
    }

    /// <summary>Whether the character at a place is a letter, a digit or an underscore, or a mark on one.</summary>
    internal static bool IsWordCharacter(string text, int index) => IsWordCharacter(text, index, out _, out _);

    private static int EndOfRun(string text, int start)
    {
        while (start < text.Length && IsWordCharacter(text, start, out _, out int length))
            start += length;
        return start;
    }

    private static bool IsWordCharacter(string text, int index, out int codePoint, out int length)
    {
        Rune.DecodeFromUtf16(text.AsSpan(index), out Rune rune, out length);
        codePoint = rune.Value;
        return codePoint == '_'
            || UnicodeProperties.GetGeneralCategory(codePoint)
                is (>= GeneralCategory.Ll and <= GeneralCategory.Lu)
                    or (>= GeneralCategory.Mc and <= GeneralCategory.Mn)
                    or (>= GeneralCategory.Nd and <= GeneralCategory.No);
    }

    private static bool IsSpace(int codePoint) =>
        codePoint is (>= '\t' and <= '\r') or (>= 0x1C and <= 0x1F) or 0x85
        || UnicodeProperties.GetGeneralCategory(codePoint) >= GeneralCategory.Zl;
}
