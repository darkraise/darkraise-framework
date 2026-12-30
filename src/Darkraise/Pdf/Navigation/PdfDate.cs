using System.Globalization;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Navigation;

/// <summary>Reads times such as <c>D:20261227093000+07'00'</c> (ISO 32000-2, 7.9.4).</summary>
internal static class PdfDate
{
    /// <summary>The time; null when it is none. What is left out is the least it can be, and the zone is UTC then.</summary>
    internal static DateTimeOffset? Read(PdfObject? written, PdfWork work)
    {
        if (written is not PdfString value)
            return null;
        ReadOnlySpan<char> text = TextString.Read(value.Bytes, work).Trim();
        if (text.StartsWith("D:"))
            text = text[2..];
        Span<int> parts = [0, 1, 1, 0, 0, 0];
        for (int i = 0; i < parts.Length && (i == 0 || (text.Length > 0 && char.IsAsciiDigit(text[0]))); i++)
        {
            int size = i == 0 ? 4 : 2;
            if (!TryTake(ref text, size, out parts[i]))
                return null;
        }

        TimeSpan zone = TimeSpan.Zero;
        if (text is ['+' or '-', ..])
        {
            bool isBehind = text[0] == '-';
            text = text[1..];
            if (!TryTake(ref text, 2, out int hours))
                return null;
            text = text.TrimStart('\'');
            int minutes = TryTake(ref text, 2, out int given) ? given : 0;
            zone = new TimeSpan(hours, minutes, 0);
            zone = isBehind ? -zone : zone;
        }

        try
        {
            return new DateTimeOffset(parts[0], parts[1], parts[2], parts[3], parts[4], parts[5], zone);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static bool TryTake(ref ReadOnlySpan<char> text, int size, out int value)
    {
        value = 0;
        if (text.Length < size || !int.TryParse(text[..size], NumberStyles.None, CultureInfo.InvariantCulture, out value))
            return false;
        text = text[size..];
        return true;
    }
}
