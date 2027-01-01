using System.Globalization;
using System.Text;

namespace Darkraise.Layout;

/// <summary>What a character does to the room that a justified line gives.</summary>
internal enum JustifiedKind : byte
{
    /// <summary>It takes none, and parts what stands beside it.</summary>
    Other,

    /// <summary>It takes none, and what stands beside it goes on as if it were not there.</summary>
    Passed,

    /// <summary>A space: room behind it.</summary>
    Space,

    /// <summary>An ideograph, a kana or a sign set like one: room on both of its sides.</summary>
    Ideograph,
}

internal static class Ideographs
{
    // First and last of each range that Chrome 150 widens, measured character by character: the ideographs, kana, full-width forms,
    // and the signs and pictures that East Asian fonts set as wide as an ideograph. Hangul is not among them.
    private static ReadOnlySpan<int> Ranges =>
        [
            0x02C7,
            0x02C7,
            0x02CA,
            0x02CB,
            0x02D9,
            0x02D9,
            0x2020,
            0x2021,
            0x2030,
            0x2030,
            0x203B,
            0x203C,
            0x2042,
            0x2042,
            0x2047,
            0x2049,
            0x2051,
            0x2051,
            0x2100,
            0x2100,
            0x2103,
            0x2103,
            0x2105,
            0x2105,
            0x2109,
            0x210A,
            0x2113,
            0x2113,
            0x2116,
            0x2116,
            0x2121,
            0x2121,
            0x212B,
            0x212B,
            0x213B,
            0x213B,
            0x2150,
            0x2152,
            0x2156,
            0x215A,
            0x2160,
            0x216B,
            0x2170,
            0x217B,
            0x217F,
            0x217F,
            0x2189,
            0x2189,
            0x2194,
            0x2195,
            0x2307,
            0x2307,
            0x2312,
            0x2312,
            0x231A,
            0x231B,
            0x23BE,
            0x23CC,
            0x23CE,
            0x23CE,
            0x23E9,
            0x23EC,
            0x23F0,
            0x23F0,
            0x23F3,
            0x23F3,
            0x2423,
            0x2423,
            0x2460,
            0x2492,
            0x249C,
            0x24FF,
            0x25A0,
            0x25A2,
            0x25AA,
            0x25AB,
            0x25B1,
            0x25B3,
            0x25B6,
            0x25B7,
            0x25BC,
            0x25BD,
            0x25C0,
            0x25C1,
            0x25C6,
            0x25C7,
            0x25C9,
            0x25C9,
            0x25CB,
            0x25CC,
            0x25CE,
            0x25D3,
            0x25E2,
            0x25E6,
            0x25EF,
            0x25EF,
            0x25FD,
            0x25FE,
            0x2600,
            0x2603,
            0x2605,
            0x2606,
            0x260E,
            0x260E,
            0x2614,
            0x2617,
            0x261D,
            0x261D,
            0x2620,
            0x2620,
            0x2640,
            0x2640,
            0x2642,
            0x2642,
            0x2648,
            0x2653,
            0x2660,
            0x266F,
            0x2672,
            0x267D,
            0x267F,
            0x267F,
            0x2693,
            0x2693,
            0x2695,
            0x2696,
            0x26A0,
            0x26A1,
            0x26A7,
            0x26A7,
            0x26AA,
            0x26AB,
            0x26BD,
            0x26BE,
            0x26C4,
            0x26C5,
            0x26CE,
            0x26CE,
            0x26D3,
            0x26D4,
            0x26EA,
            0x26EA,
            0x26F2,
            0x26F3,
            0x26F5,
            0x26F5,
            0x26F9,
            0x26FA,
            0x26FD,
            0x26FD,
            0x2705,
            0x2705,
            0x2708,
            0x2708,
            0x270A,
            0x270D,
            0x2713,
            0x2713,
            0x271A,
            0x271A,
            0x2728,
            0x2728,
            0x273F,
            0x2740,
            0x2744,
            0x2744,
            0x274C,
            0x274C,
            0x274E,
            0x274E,
            0x2753,
            0x2757,
            0x2763,
            0x2764,
            0x2776,
            0x277F,
            0x2795,
            0x2797,
            0x27A1,
            0x27A1,
            0x27B0,
            0x27B0,
            0x27BF,
            0x27BF,
            0x2B1A,
            0x2B1C,
            0x2B50,
            0x2B50,
            0x2B55,
            0x2B55,
            0x2E80,
            0x2FDF,
            0x2FF0,
            0x3029,
            0x3031,
            0x3098,
            0x309B,
            0x312F,
            0x3190,
            0x31EF,
            0x3200,
            0x9FFF,
            0xF860,
            0xF862,
            0xF900,
            0xFAFF,
            0xFE10,
            0xFE12,
            0xFE19,
            0xFE19,
            0xFE30,
            0xFE6F,
            0xFF00,
            0xFF0C,
            0xFF0E,
            0xFF1A,
            0xFF1D,
            0xFF1D,
            0xFF1F,
            0xFF9D,
            0xFFA1,
            0xFFEF,
            0x16FE0,
            0x16FE3,
            0x16FE5,
            0x16FEF,
            0x16FF2,
            0x18AFF,
            0x1B000,
            0x1B12F,
            0x1B170,
            0x1B2FF,
            0x1F004,
            0x1F004,
            0x1F0CF,
            0x1F0CF,
            0x1F100,
            0x1F100,
            0x1F110,
            0x1F129,
            0x1F130,
            0x1F149,
            0x1F150,
            0x1F169,
            0x1F170,
            0x1F189,
            0x1F18E,
            0x1F18E,
            0x1F191,
            0x1F19A,
            0x1F1E6,
            0x1F3FA,
            0x1F400,
            0x1F6FF,
            0x1F7E0,
            0x1F7EB,
            0x1F7F0,
            0x1F7F0,
            0x1F900,
            0x1F9FF,
            0x1FA70,
            0x1FA7C,
            0x1FA80,
            0x1FA8A,
            0x1FA8E,
            0x1FAC6,
            0x1FAC8,
            0x1FADC,
            0x1FADF,
            0x1FAEA,
            0x1FAEF,
            0x1FAF8,
            0x20000,
            0x2FFFF,
        ];

    internal static JustifiedKind KindOf(ReadOnlySpan<char> text, int c)
    {
        char unit = text[c];
        if (unit is ' ' or '\u00A0')
            return JustifiedKind.Space;
        if (unit < 0xAD)
            return JustifiedKind.Other;
        if (Rune.DecodeFromUtf16(text[c..], out Rune rune, out _) != System.Buffers.OperationStatus.Done)
            return JustifiedKind.Other;
        if (IsIdeograph(rune.Value))
            return JustifiedKind.Ideograph;
        return
            Rune.GetUnicodeCategory(rune)
                is UnicodeCategory.NonSpacingMark
                    or UnicodeCategory.SpacingCombiningMark
                    or UnicodeCategory.EnclosingMark
                    or UnicodeCategory.Format
            ? JustifiedKind.Passed
            : JustifiedKind.Other;
    }

    // Finds the places among some characters that share free room, and counts them: behind each space, and on both sides of an
    // ideograph, once between two of them. There is none in front of the first character and behind the last one.
    // Solid: the characters that take none, as of a base that is spread already; null for none.
    internal static int FindRooms(InlineContent content, int first, int last, CharacterRooms[] rooms, bool[]? solid = null)
    {
        int count = 0;
        int lastBehind = -1;
        bool isGiven = true;
        for (int c = first; c <= last; c++)
        {
            rooms[c] = CharacterRooms.None;
            if (content.Flags[c] == CharFlags.Joined)
                continue;
            JustifiedKind kind =
                solid?[c] != true && content.Items[content.ItemOf[c]].Kind == InlineItemKind.Text
                    ? KindOf(content.Text, c)
                    : JustifiedKind.Other;
            if (kind == JustifiedKind.Passed)
                continue;
            if (kind == JustifiedKind.Ideograph && !isGiven)
            {
                rooms[c] = CharacterRooms.Before;
                count++;
            }
            isGiven = kind is JustifiedKind.Space or JustifiedKind.Ideograph;
            lastBehind = -1;
            if (!isGiven || kind == JustifiedKind.Space && c == first)
                continue;
            rooms[c] |= CharacterRooms.Behind;
            lastBehind = c;
            count++;
        }
        if (lastBehind < 0)
            return count;
        rooms[lastBehind] &= ~CharacterRooms.Behind;
        return count - 1;
    }

    internal static bool IsIdeograph(int codePoint)
    {
        ReadOnlySpan<int> ranges = Ranges;
        (int low, int high) = (0, ranges.Length / 2);
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (codePoint > ranges[2 * middle + 1])
                low = middle + 1;
            else
                high = middle;
        }
        return 2 * low < ranges.Length && codePoint >= ranges[2 * low];
    }
}
