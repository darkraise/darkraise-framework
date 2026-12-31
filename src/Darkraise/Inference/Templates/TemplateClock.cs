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
            i += isShort ? 2 : 1;
            char directive = i < format.Length ? format[i] : default;
            if (directive == '%')
            {
                text.Append('%');
                continue;
            }

            string written = Write(now, directive);
            text.Append(isShort && written.StartsWith('0') ? written[1..] : written);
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
