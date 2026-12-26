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
    private const int ShortLength = 256;

    /// <summary>
    /// Escapes line breaks, control characters, bidirectional controls and zero-width characters, and cuts the text where it is
    /// told to.
    /// </summary>
    /// <remarks>
    /// A line feed, a carriage return and a tab become <c>\n</c>, <c>\r</c> and <c>\t</c>, and every other of these characters
    /// becomes <c>\u</c> and its four hexadecimal digits. A backslash becomes two, so that the text cannot pretend to hold an
    /// escape.
    /// </remarks>
    /// <param name="text">The text.</param>
    /// <param name="maxLength">
    /// The most characters of <paramref name="text"/> that are kept. Behind a text that has more, the result says how many
    /// are missing, as in <c>…(+12 chars)</c>. By default the text is whole, however long it is: give a number for a text of a
    /// server that goes into a log or a single line. The end is what is cut, where a path has the name of its file.
    /// </param>
    /// <param name="keepLineBreaks">
    /// True leaves line breaks and tabs as they are, for a text that is shown in lines, such as a banner. A carriage return
    /// stays only directly before a line feed: alone it takes a terminal back to the start of the line, and what follows
    /// writes over it.
    /// </param>
    /// <returns>The escaped text. It is <paramref name="text"/> itself when nothing had to change.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxLength"/> is negative.</exception>
    public static string Escape(string text, int maxLength = int.MaxValue, bool keepLineBreaks = false)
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

    // What the module itself quotes in a line of a log or in a message, which has to stay short: 256 characters of it.
    internal static string EscapeShort(string text) => Escape(text, ShortLength);

    internal static string EscapeShort(ReadOnlySpan<byte> utf8) => Escape(utf8, ShortLength);

    // Bytes that are not UTF-8 become U+FFFD. Only what is kept is decoded: a packet's worth of text costs one count.
    internal static string Escape(ReadOnlySpan<byte> utf8, int maxLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxLength);
        int capacity = Math.Min(utf8.Length, maxLength);
        Span<char> decoded = capacity <= StackLength ? stackalloc char[StackLength] : new char[capacity];
        // Fills what it can and never writes half of a surrogate pair.
        Utf8.ToUtf16(utf8, decoded[..capacity], out _, out int kept);
        return Build(decoded[..kept], Encoding.UTF8.GetCharCount(utf8) - kept, keepLineBreaks: false);
    }

    // A path of this machine as it is, for the backslashes of one of Windows would double, unless it holds a character that must
    // not be shown.
    internal static string EscapePath(string path) =>
        path.Any(static c => c != '\\' && IsEscaped(c)) ? Escape(path, maxLength: 1_024) : path;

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

    // Measures first and then writes into the text itself. A peer chooses how many characters have to be escaped, and the
    // formatter of an interpolated text boxes each one's number while the JIT has its instrumented code in use.
    private static string Build(ReadOnlySpan<char> text, int omitted, bool keepLineBreaks)
    {
        string note = omitted > 0 ? string.Create(CultureInfo.InvariantCulture, $"…(+{omitted} chars)") : "";
        int length = checked(text.Length + note.Length);
        ReadOnlySpan<char> rest = text;
        for (int next; (next = IndexOfEscaped(rest, keepLineBreaks)) >= 0; rest = rest[(next + 1)..])
        {
            length = checked(length + (ShortEscape(rest[next]) == default ? 5 : 1));
        }

        return string.Create(length, new Parts(text, note, keepLineBreaks), static (target, parts) => Write(target, parts));
    }

    private static void Write(Span<char> target, Parts parts)
    {
        ReadOnlySpan<char> text = parts.Text;
        for (int next; (next = IndexOfEscaped(text, parts.KeepLineBreaks)) >= 0; text = text[(next + 1)..])
        {
            text[..next].CopyTo(target);
            target = target[next..];
            char c = text[next];
            char letter = ShortEscape(c);
            target[0] = '\\';
            if (letter != default)
            {
                target[1] = letter;
                target = target[2..];
                continue;
            }

            target[1] = 'u';
            for (int digit = 0; digit < 4; digit++)
            {
                target[2 + digit] = "0123456789ABCDEF"[(c >> (12 - (4 * digit))) & 0xF];
            }

            target = target[6..];
        }

        text.CopyTo(target);
        parts.Note.CopyTo(target[text.Length..]);
    }

    // The one character that stands behind the backslash, or NUL for a character that is written as \u and four digits.
    private static char ShortEscape(char c) =>
        c switch
        {
            '\\' => '\\',
            '\r' => 'r',
            '\n' => 'n',
            '\t' => 't',
            _ => default,
        };

    private readonly ref struct Parts(ReadOnlySpan<char> text, string note, bool keepLineBreaks)
    {
        public ReadOnlySpan<char> Text { get; } = text;
        public string Note { get; } = note;
        public bool KeepLineBreaks { get; } = keepLineBreaks;
    }
}
