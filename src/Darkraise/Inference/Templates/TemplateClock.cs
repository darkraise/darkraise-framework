using System.Globalization;
using System.Text;

namespace Darkraise.Inference.Templates;

/// <summary>Writes a date as Python's <c>strftime</c> does, in English whatever the culture is.</summary>
internal static class TemplateClock
{
    internal static string Format(DateTimeOffset now, string format, TemplateBudget budget)
    {
        StringBuilder text = new();
        for (int i = 0; i < format.Length; i++)
        {
            if (format[i] != '%')
            {
                text.Append(format[i]);
                continue;
            }

            budget.Spend();
            // The minus takes away the zero before a number.
            bool isShort = i + 1 < format.Length && format[i + 1] == '-';
            int start = i;
            i += isShort ? 2 : 1;
            if (i >= format.Length)
            {
                // What ends too early stays as it is.
                text.Append(format, start, format.Length - start);
                break;
            }

            if (format[i] == '%')
            {
                text.Append('%');
                continue;
            }

            string written = Write(now, format[i]);
            // A whole date or time keeps its zeros.
            if (isShort && written.Length <= 3)
                written = written[..^1].TrimStart('0') + written[^1];
            text.Append(written);
        }

        return text.ToString();
    }

    private static string Write(DateTimeOffset now, char directive)
    {
        if (directive == 'j')
            return now.DayOfYear.ToString("000", CultureInfo.InvariantCulture);
        string pattern = directive switch
        {
            'Y' => "yyyy",
            'y' => "yy",
            'm' => "MM",
            'd' => "dd",
            'B' => "MMMM",
            'b' => "MMM",
            'A' => "dddd",
            'a' => "ddd",
            'H' => "HH",
            'I' => "hh",
            'M' => "mm",
            'S' => "ss",
            'p' => "tt",
            'F' => "yyyy-MM-dd",
            'T' => "HH:mm:ss",
            _ => throw new TemplateFailure("it asks 'strftime_now' for a form of the date that is not supported"),
        };
        return now.ToString(pattern, CultureInfo.InvariantCulture);
    }
}
