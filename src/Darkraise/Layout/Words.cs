using System.Globalization;
using System.Text;

namespace Darkraise.Layout;

// How a character stands to the word before it.
internal enum WordPlace : byte
{
    // It starts a word, or belongs to none.
    Start,
    Inside,

    // It belongs to the word if the letter or digit after it does.
    Joiner,
}

// Reads the words of a text one character after another, by the rule Chrome's double click and text-transform: capitalize
// share: letters, digits and connector punctuation, each with the marks and format characters after it. An apostrophe
// joins two letters or two digits, a middle dot two letters, a comma, full stop or semicolon two digits. A run of Han,
// kana or Hangul is one word here; Chrome divides it with a dictionary.
internal struct WordScan
{
    [Flags]
    private enum Part : byte
    {
        None = 0,
        Letter = 1,
        Digit = 2,
        Connector = 4,
        Ideograph = 8,
        Mark = 16,
    }

    // The word's last part, and what must follow a joining character for the word to go on.
    private Part _last;
    private Part _awaited;

    internal readonly bool InWord => _last != Part.None;

    // Reads the character that starts at a place in the text.
    internal WordPlace Next(ReadOnlySpan<char> text, int start)
    {
        Rune.DecodeFromUtf16(text[start..], out Rune character, out _);
        Part part = PartOf(character);
        if (part == Part.Mark)
            return _awaited == Part.None ? WordPlace.Inside : WordPlace.Joiner;
        if (part != Part.None)
        {
            bool goesOn =
                _awaited != Part.None
                    ? (part & _awaited) != 0
                    : _last != Part.None && (part == Part.Ideograph) == (_last == Part.Ideograph);
            _last = part;
            _awaited = Part.None;
            return goesOn ? WordPlace.Inside : WordPlace.Start;
        }
        _awaited = _awaited == Part.None ? _last & Joined(character.Value) : Part.None;
        if (_awaited != Part.None)
            return WordPlace.Joiner;
        _last = Part.None;
        return WordPlace.Start;
    }

    // The word at a place in a text, or the white space or the one other character there.
    internal static (int Start, int End, bool IsWord) Around(ReadOnlySpan<char> text, int index)
    {
        bool space = IsSpace(text[index]);
        int from = index;
        while (from > 0 && IsSpace(text[from - 1]) == space)
            from--;
        int to = index + 1;
        while (to < text.Length && IsSpace(text[to]) == space)
            to++;
        if (space)
            return (from, to, false);

        var scan = new WordScan();
        int start = from;
        bool isWord = false;
        // The first of the joining characters met since the word's last part, or -1.
        int joiner = -1;
        for (int at = from; ; at += Characters.LengthAt(text, at))
        {
            WordPlace place = at < to ? scan.Next(text, at) : WordPlace.Start;
            if (place == WordPlace.Joiner)
            {
                if (joiner < 0)
                    joiner = at;
                continue;
            }
            if (place == WordPlace.Start)
            {
                // A joining character with nothing to join stands alone behind the word.
                int end = joiner < 0 ? at : joiner;
                if (index < end)
                    return (start, end, isWord);
                if (index < at)
                    return (end, at, false);
                start = at;
                isWord = scan.InWord;
            }
            joiner = -1;
        }
    }

    // The narrow no-break space, which groups the digits of French numbers, is part of the word it stands in.
    private static bool IsSpace(char c) => c != '\u202F' && char.IsWhiteSpace(c);

    // What a character that is no part of a word joins, when one of them stands on either side of it.
    private static Part Joined(int c) =>
        c switch
        {
            '\'' or '\u2018' or '\u2019' => Part.Letter | Part.Digit,
            '\u00B7' or '\u0387' or '\u2027' => Part.Letter,
            ',' or '.' or ';' or '\u060C' or '\u066B' or '\u066C' => Part.Digit,
            _ => Part.None,
        };

    private static Part PartOf(Rune character)
    {
        if (character.IsAscii)
        {
            char c = (char)character.Value;
            return char.IsAsciiLetter(c) ? Part.Letter
                : char.IsAsciiDigit(c) ? Part.Digit
                : c == '_' ? Part.Connector
                : Part.None;
        }
        return Rune.GetUnicodeCategory(character) switch
        {
            UnicodeCategory.UppercaseLetter
            or UnicodeCategory.LowercaseLetter
            or UnicodeCategory.TitlecaseLetter
            or UnicodeCategory.ModifierLetter
            or UnicodeCategory.OtherLetter
            or UnicodeCategory.LetterNumber => IsEastAsian(character.Value) ? Part.Ideograph : Part.Letter,
            UnicodeCategory.DecimalDigitNumber => Part.Digit,
            UnicodeCategory.ConnectorPunctuation => Part.Connector,
            UnicodeCategory.SpaceSeparator when character.Value == '\u202F' => Part.Connector,
            UnicodeCategory.Format when character.Value == '\u200B' => Part.None,
            UnicodeCategory.NonSpacingMark
            or UnicodeCategory.SpacingCombiningMark
            or UnicodeCategory.EnclosingMark
            or UnicodeCategory.Format => Part.Mark,
            _ => Part.None,
        };
    }

    // Han, kana and Hangul letters, which make no word with others.
    private static bool IsEastAsian(int c) =>
        c
            is (>= 0x3005 and <= 0x30FF)
                or (>= 0x31F0 and <= 0x31FF)
                or (>= 0x3400 and <= 0x4DBF)
                or (>= 0x4E00 and <= 0x9FFF)
                or (>= 0xAC00 and <= 0xD7AF)
                or (>= 0xF900 and <= 0xFAFF)
                or (>= 0xFF66 and <= 0xFF9F)
                or (>= 0x20000 and <= 0x3FFFF);
}
