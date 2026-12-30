namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Runtime.InteropServices;
using Darkraise.Text.Unicode;

// Finds the characters a text asks to have shown as emoji, with U+FE0F after them, a skin tone or another emoji joined to
// them as browsers read it, and gives them to the emoji font. DirectWrite keeps the text's own font wherever that has the
// character, as most have the digits of keycaps.
internal static class EmojiSequences
{
    private const char Selector = '\uFE0F';
    private const char Joiner = '\u200D';

    // The first half of the skin tones, U+1F3FB to U+1F3FF.
    private const char ToneStart = '\uD83C';

    // Measuring and shaping a text both call this, so that they agree.
    internal static void UseEmojiFont(IDWriteTextLayout layout, string text)
    {
        List<(int Start, int Length)> sequences = Find(text);
        if (sequences.Count == 0)
            return;
        // The text's collection can be one the application registered, which has no emoji font.
        Marshal.ThrowExceptionForHR(
            D2DFactoryManager.DWriteFactory.GetSystemFontCollection(out IntPtr system, checkForUpdates: 0)
        );
        try
        {
            foreach ((int start, int length) in sequences)
            {
                var range = new DWRITE_TEXT_RANGE((uint)start, (uint)length);
                Marshal.ThrowExceptionForHR(layout.SetFontCollection_Layout(system, range));
                Marshal.ThrowExceptionForHR(layout.SetFontFamilyName("Segoe UI Emoji", range));
            }
        }
        finally
        {
            Marshal.Release(system);
        }
    }

    // In UTF-16 units: a digit, the selector and the keycap around them are one sequence, and so are emoji joined by U+200D.
    internal static List<(int Start, int Length)> Find(ReadOnlySpan<char> text)
    {
        var found = new List<(int, int)>();
        if (!text.ContainsAny(Selector, Joiner, ToneStart))
            return found;
        foreach (var cluster in Graphemes.Enumerate(text))
            if (IsEmoji(text[cluster.Start]) && AsksForEmoji(text.Slice(cluster.Start + 1, cluster.Length - 1)))
                found.Add((cluster.Start, cluster.Length));
        return found;
    }

    // Whether what follows an emoji's first unit in its cluster makes it a picture.
    private static bool AsksForEmoji(ReadOnlySpan<char> rest)
    {
        for (int i = 0; i < rest.Length; i++)
            if (
                rest[i] == Selector
                || i + 1 < rest.Length
                    && (
                        rest[i] == Joiner && IsEmoji(rest[i + 1])
                        || rest[i] == ToneStart && rest[i + 1] is >= '\uDFFB' and <= '\uDFFF'
                    )
            )
                return true;
        return false;
    }

    // The emoji below U+10000 but #, * and the digits, which are letters of any text.
    internal static IEnumerable<(uint First, uint Last)> Symbols =>
        EmojiRanges[6..].Chunk(2).Select(range => ((uint)range[0], (uint)range[1]));

    // Whether a character, or the pair it starts, is an emoji; the selector does nothing after any other.
    internal static bool IsEmoji(char first)
    {
        if (first is >= '\uD83C' and <= '\uD83E')
            return true;
        for (int i = 0; i < EmojiRanges.Length; i += 2)
            if (first >= EmojiRanges[i] && first <= EmojiRanges[i + 1])
                return true;
        return false;
    }

    // Unicode's Emoji property below U+10000: the first and the last character of each range.
    private const string EmojiRanges =
        "##**09\u00A9\u00A9\u00AE\u00AE\u203C\u203C\u2049\u2049\u2122\u2122\u2139\u2139\u2194\u2199\u21A9\u21AA"
        + "\u231A\u231B\u2328\u2328\u23CF\u23CF\u23E9\u23F3\u23F8\u23FA\u24C2\u24C2\u25AA\u25AB\u25B6\u25B6\u25C0\u25C0"
        + "\u25FB\u25FE\u2600\u2604\u260E\u260E\u2611\u2611\u2614\u2615\u2618\u2618\u261D\u261D\u2620\u2620\u2622\u2623"
        + "\u2626\u2626\u262A\u262A\u262E\u262F\u2638\u263A\u2640\u2640\u2642\u2642\u2648\u2653\u265F\u2660\u2663\u2663"
        + "\u2665\u2666\u2668\u2668\u267B\u267B\u267E\u267F\u2692\u2697\u2699\u2699\u269B\u269C\u26A0\u26A1\u26A7\u26A7"
        + "\u26AA\u26AB\u26B0\u26B1\u26BD\u26BE\u26C4\u26C5\u26C8\u26C8\u26CE\u26CF\u26D1\u26D1\u26D3\u26D4\u26E9\u26EA"
        + "\u26F0\u26F5\u26F7\u26FA\u26FD\u26FD\u2702\u2702\u2705\u2705\u2708\u270D\u270F\u270F\u2712\u2712\u2714\u2714"
        + "\u2716\u2716\u271D\u271D\u2721\u2721\u2728\u2728\u2733\u2734\u2744\u2744\u2747\u2747\u274C\u274C\u274E\u274E"
        + "\u2753\u2755\u2757\u2757\u2763\u2764\u2795\u2797\u27A1\u27A1\u27B0\u27B0\u27BF\u27BF\u2934\u2935\u2B05\u2B07"
        + "\u2B1B\u2B1C\u2B50\u2B50\u2B55\u2B55\u3030\u3030\u303D\u303D\u3297\u3297\u3299\u3299";
}
