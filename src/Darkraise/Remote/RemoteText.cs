using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Unicode;

namespace Darkraise.Remote;

/// <summary>Makes text of a server or a file safe to show in a terminal and to log.</summary>
/// <remarks>
/// A banner, a prompt, a file name or the comment of a key is whatever its author chose. As it came it can forge a line of a
/// log, drive a terminal, reorder what a reader sees or hide a part of it.
/// </remarks>
[Experimental("DRREMOTE001")]
public static class RemoteText
{
    private const int StackLength = 256;

    /// <summary>
    /// Escapes line breaks, control characters, bidirectional controls and zero-width characters, and cuts a text that is
    /// too long.
    /// </summary>
    /// <remarks>
    /// A line feed, a carriage return and a tab become <c>\n</c>, <c>\r</c> and <c>\t</c>, and every other of these characters
    /// becomes <c>\u</c> and its four hexadecimal digits. A backslash becomes two, so that the text cannot pretend to hold an
    /// escape.
    /// </remarks>
    /// <param name="text">The text.</param>
    /// <param name="maxLength">
    /// The most characters of <paramref name="text"/> that are kept. Behind a text that has more, the result says how many
    /// are missing, as in <c>…(+12 chars)</c>.
    /// </param>
    /// <param name="keepLineBreaks">
    /// True leaves line breaks and tabs as they are, for a text that is shown in lines, such as a banner. A carriage return
    /// stays only directly before a line feed: alone it takes a terminal back to the start of the line, and what follows
    /// writes over it.
    /// </param>
    /// <returns>The escaped text. It is <paramref name="text"/> itself when nothing had to change.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxLength"/> is negative.</exception>
    public static string Escape(string text, int maxLength = 256, bool keepLineBreaks = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfNegative(maxLength);
        int kept = Math.Min(text.Length, maxLength);
        if (kept > 0 && kept < text.Length && char.IsSurrogatePair(text[kept - 1], text[kept]))
        {
            kept--;
        }

        return kept == text.Length && IndexOfEscaped(text, keepLineBreaks) < 0
            ? text
            : Build(text.AsSpan(0, kept), text.Length - kept, keepLineBreaks);
    }

    // Bytes that are not UTF-8 become U+FFFD. Only what is kept is decoded: a packet's worth of text costs one count.
    internal static string Escape(ReadOnlySpan<byte> utf8, int maxLength = 256)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxLength);
        int capacity = Math.Min(utf8.Length, maxLength);
        Span<char> decoded = capacity <= StackLength ? stackalloc char[StackLength] : new char[capacity];
        // Fills what it can and never writes half of a surrogate pair.
        Utf8.ToUtf16(utf8, decoded[..capacity], out _, out int kept);
        return Build(decoded[..kept], Encoding.UTF8.GetCharCount(utf8) - kept, keepLineBreaks: false);
    }

    // Whether Escape replaces this character where it keeps no line breaks. The database drivers have the same rules in a
    // helper this module may not reference.
    internal static bool IsEscaped(char c) =>
        c == '\\'
        || char.IsControl(c)
        || c is '\u2028' or '\u2029' or '\u061C' or '\u2060' or '\uFEFF'
        || c is >= '\u200B' and <= '\u200F'
        || c is >= '\u202A' and <= '\u202E'
        || c is >= '\u2066' and <= '\u2069';

    private static int IndexOfEscaped(ReadOnlySpan<char> text, bool keepLineBreaks)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (IsEscaped(text[i]) && !(keepLineBreaks && StartsWithLineBreak(text[i..])))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool StartsWithLineBreak(ReadOnlySpan<char> text) => text is ['\n' or '\t', ..] or ['\r', '\n', ..];

    private static string Build(ReadOnlySpan<char> text, int omitted, bool keepLineBreaks)
    {
        var escaped = new StringBuilder(text.Length + 16);
        while (!text.IsEmpty)
        {
            int next = IndexOfEscaped(text, keepLineBreaks);
            if (next < 0)
            {
                escaped.Append(text);
                break;
            }

            escaped.Append(text[..next]);
            char c = text[next];
            _ = c switch
            {
                '\\' => escaped.Append(@"\\"),
                '\r' => escaped.Append(@"\r"),
                '\n' => escaped.Append(@"\n"),
                '\t' => escaped.Append(@"\t"),
                _ => escaped.Append(CultureInfo.InvariantCulture, $"\\u{(int)c:X4}"),
            };
            text = text[(next + 1)..];
        }

        if (omitted > 0)
        {
            escaped.Append(CultureInfo.InvariantCulture, $"…(+{omitted} chars)");
        }

        return escaped.ToString();
    }
}
