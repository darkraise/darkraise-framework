using System.Globalization;

namespace Darkraise.Documents.Epub.Overlays;

/// <summary>The times of a media overlay: <c>0:01:02.5</c>, <c>01:02.5</c>, <c>62.5s</c>, <c>1.5min</c>, <c>900ms</c>.</summary>
internal static class SmilClock
{
    internal static bool TryParse(string? text, out TimeSpan value)
    {
        value = default;
        text = text?.Trim();
        if (string.IsNullOrEmpty(text))
            return false;
        double seconds;
        string[] parts = text.Split(':');
        if (parts.Length is 2 or 3)
        {
            // Hours may be any number; minutes and seconds have two digits.
            string second = parts[^1],
                minute = parts[^2];
            if (
                !TryReadNumber(second, out double s)
                || second.Split('.')[0].Length != 2
                || s >= 60
                || !IsDigits(minute)
                || minute.Length != 2
                || !int.TryParse(minute, NumberStyles.None, CultureInfo.InvariantCulture, out int m)
                || m >= 60
            )
                return false;
            double h = 0;
            if (parts.Length == 3 && (!IsDigits(parts[0]) || !TryReadNumber(parts[0], out h)))
                return false;
            seconds = (h * 3600) + (m * 60) + s;
        }
        else if (parts.Length == 1)
        {
            (string number, double unit) =
                text.EndsWith("ms", StringComparison.Ordinal) ? (text[..^2], 0.001)
                : text.EndsWith("min", StringComparison.Ordinal) ? (text[..^3], 60)
                : text.EndsWith('h') ? (text[..^1], 3600)
                : text.EndsWith('s') ? (text[..^1], 1.0)
                : (text, 1.0);
            if (!TryReadNumber(number, out seconds))
                return false;
            seconds *= unit;
        }
        else
        {
            return false;
        }

        // No recording is longer, and more does not fit.
        if (!(seconds <= TimeSpan.FromDays(10_000).TotalSeconds))
            return false;
        value = TimeSpan.FromTicks((long)Math.Round(seconds * TimeSpan.TicksPerSecond));
        return true;
    }

    private static bool IsDigits(string text) => text.Length > 0 && text.All(char.IsAsciiDigit);

    private static bool TryReadNumber(string text, out double value)
    {
        value = 0;
        return text.Length > 0
            && char.IsAsciiDigit(text[0])
            && char.IsAsciiDigit(text[^1])
            && double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
    }
}
