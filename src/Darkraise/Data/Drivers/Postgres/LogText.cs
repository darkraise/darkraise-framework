using System.Globalization;
using System.Text;

namespace Darkraise.Data.Drivers.Postgres;

// Text from a caller or a server written into a log line or an exception message: escaping line breaks, controls,
// bidirectional controls and zero-width characters keeps it from forging a line, reordering what a reader sees or
// hiding part of it, and the cap bounds its size.
internal static class LogText
{
    public static void Append(StringBuilder line, string value, int maxChars)
    {
        int omitted = AppendEscaped(line, value, maxChars, quoted: false);
        AppendOmitted(line, omitted);
    }

    // A parameter value between quotes, its quotes doubled; the cap's marker follows the closing quote.
    public static void AppendQuoted(StringBuilder line, string value, int maxChars)
    {
        line.Append('\'');
        int omitted = AppendEscaped(line, value, maxChars, quoted: true);
        line.Append('\'');
        AppendOmitted(line, omitted);
    }

    private static int AppendEscaped(StringBuilder line, string value, int maxChars, bool quoted)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(value);
        ArgumentOutOfRangeException.ThrowIfNegative(maxChars);

        int end = Math.Min(value.Length, maxChars);
        if (end > 0 && end < value.Length && char.IsHighSurrogate(value[end - 1]) && char.IsLowSurrogate(value[end]))
        {
            end--;
        }

        int start = 0;
        for (int i = 0; i < end; i++)
        {
            char c = value[i];
            if (!NeedsEscape(c, quoted))
            {
                continue;
            }

            line.Append(value, start, i - start);
            _ = c switch
            {
                '\\' => line.Append(@"\\"),
                '\r' => line.Append(@"\r"),
                '\n' => line.Append(@"\n"),
                '\t' => line.Append(@"\t"),
                '\'' => line.Append("''"),
                _ => line.Append(CultureInfo.InvariantCulture, $"\\u{(int)c:X4}"),
            };
            start = i + 1;
        }

        line.Append(value, start, end - start);
        return value.Length - end;
    }

    private static bool NeedsEscape(char c, bool quoted) =>
        c == '\\'
        || (c == '\'' && quoted)
        || char.IsControl(c)
        || c is (char)0x2028 or (char)0x2029
        || c is >= (char)0x202A and <= (char)0x202E
        || c is >= (char)0x2066 and <= (char)0x2069
        || c is (char)0x061C or (char)0x2060 or (char)0xFEFF
        || c is >= (char)0x200B and <= (char)0x200F;

    private static void AppendOmitted(StringBuilder line, int omitted)
    {
        if (omitted > 0)
        {
            line.Append(CultureInfo.InvariantCulture, $"…(+{omitted} chars)");
        }
    }
}
