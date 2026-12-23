using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Unicode;

namespace Darkraise.Remote;

// Text of a peer or a file on its way into a log line or an exception message. Escaping line breaks, control characters,
// bidirectional controls and zero-width characters keeps it from forging a line, driving a terminal, reordering what a
// reader sees or hiding a part of it, and the cap bounds its size. The backslash is escaped too, so that the text cannot
// pretend to hold an escape. The database drivers have the same rules in a helper this module may not reference.
[Experimental("DRREMOTE001")]
internal static class RemoteText
{
    private const int StackLength = 256;

    // maxLength counts the characters of the text, not those of the result, which says how many it left out.
    public static string Escape(string text, int maxLength = 256)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfNegative(maxLength);
        int kept = Math.Min(text.Length, maxLength);
        if (kept > 0 && kept < text.Length && char.IsSurrogatePair(text[kept - 1], text[kept]))
        {
            kept--;
        }

        return kept == text.Length && IndexOfEscaped(text) < 0 ? text : Build(text.AsSpan(0, kept), text.Length - kept);
    }

    // Bytes that are not UTF-8 become U+FFFD. Only what is kept is decoded: a packet's worth of text costs one count.
    public static string Escape(ReadOnlySpan<byte> utf8, int maxLength = 256)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxLength);
        int capacity = Math.Min(utf8.Length, maxLength);
        Span<char> decoded = capacity <= StackLength ? stackalloc char[StackLength] : new char[capacity];
        // Fills what it can and never writes half of a surrogate pair.
        Utf8.ToUtf16(utf8, decoded[..capacity], out _, out int kept);
        return Build(decoded[..kept], Encoding.UTF8.GetCharCount(utf8) - kept);
    }

    // Whether Escape replaces this character.
    public static bool IsEscaped(char c) =>
        c == '\\'
        || char.IsControl(c)
        || c is '\u2028' or '\u2029' or '\u061C' or '\u2060' or '\uFEFF'
        || c is >= '\u200B' and <= '\u200F'
        || c is >= '\u202A' and <= '\u202E'
        || c is >= '\u2066' and <= '\u2069';

    private static int IndexOfEscaped(ReadOnlySpan<char> text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (IsEscaped(text[i]))
            {
                return i;
            }
        }

        return -1;
    }

    private static string Build(ReadOnlySpan<char> text, int omitted)
    {
        var escaped = new StringBuilder(text.Length + 16);
        while (!text.IsEmpty)
        {
            int next = IndexOfEscaped(text);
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
