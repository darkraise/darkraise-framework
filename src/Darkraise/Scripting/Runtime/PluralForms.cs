using System.Globalization;

namespace Darkraise.Scripting.Runtime;

/// <summary>
/// Which form of a word a number asks for in a language (Unicode CLDR's plural rules), of the languages whose dates and
/// numbers are known too; English for the others.
/// </summary>
internal static class PluralForms
{
    private const string Languages =
        " en de nl sv fi da nb no it es pt pt-PT fr pl ru uk cs sk hu ro bg hr el tr ja zh ko vi id hi he ";

    /// <summary>The first language asked for whose rules are known.</summary>
    public static string LanguageOf(IEnumerable<string> asked)
    {
        foreach (string tag in asked)
        {
            LanguageTag id = LanguageTag.Parse(tag);
            string full = $"{id.Language}-{id.Region}";
            if (full == "pt-PT")
                return full;
            if (id.Language.Length > 0 && Languages.Contains($" {id.Language} ", StringComparison.Ordinal))
                return id.Language;
        }
        return "en";
    }

    /// <summary>The forms a language has.</summary>
    public static string[] Categories(string language, bool isOrdinal) =>
        isOrdinal
            ? language switch
            {
                "en" => ["one", "two", "few", "other"],
                "it" => ["many", "other"],
                "sv" or "fr" or "vi" or "ro" or "hu" => ["one", "other"],
                "uk" => ["few", "other"],
                "hi" => ["one", "two", "few", "many", "other"],
                _ => ["other"],
            }
            : language switch
            {
                "ja" or "zh" or "ko" or "vi" or "id" => ["other"],
                "it" or "es" or "pt" or "pt-PT" or "fr" => ["one", "many", "other"],
                "pl" or "ru" or "uk" or "cs" or "sk" => ["one", "few", "many", "other"],
                "ro" or "hr" => ["one", "few", "other"],
                "he" => ["one", "two", "other"],
                _ => ["one", "other"],
            };

    /// <summary>The form for a number that is written without a sign and without groups, with a point.</summary>
    public static string Select(string language, bool isOrdinal, string text)
    {
        int point = text.IndexOf('.');
        string whole = point < 0 ? text : text[..point];
        string fraction = point < 0 ? "" : text[(point + 1)..];
        if (whole.Length == 0 || !whole.All(char.IsAsciiDigit) || !fraction.All(char.IsAsciiDigit))
            return "other";
        // The last six digits tell all that the rules ask of a number, besides whether there are more.
        int last = int.Parse(whole.AsSpan(Math.Max(0, whole.Length - 6)), CultureInfo.InvariantCulture);
        bool isLong = whole.AsSpan(0, Math.Max(0, whole.Length - 6)).ContainsAnyExcept('0');
        bool isWhole = !fraction.AsSpan().ContainsAnyExcept('0');
        return isOrdinal
            ? isWhole
                ? Ordinal(language, last, isLong)
                : "other"
            : Cardinal(language, last, isLong, fraction, isWhole);
    }

    private static string Cardinal(string language, int last, bool isLong, string fraction, bool isWhole)
    {
        // As the rules name them: v = 0, and i = 0 or 1.
        bool isPlain = fraction.Length == 0;
        bool isZero = last == 0 && !isLong;
        bool isOne = last == 1 && !isLong;
        int ten = last % 10;
        int hundred = last % 100;
        bool isMillions = isLong && last == 0 && isPlain;
        bool isTeen = hundred is >= 11 and <= 14;
        switch (language)
        {
            case "ja" or "zh" or "ko" or "vi" or "id":
                return "other";
            case "es":
                return isOne && isWhole ? "one"
                    : isMillions ? "many"
                    : "other";
            case "it" or "pt-PT":
                return isOne && isPlain ? "one"
                    : isMillions ? "many"
                    : "other";
            case "fr" or "pt":
                return isZero || isOne ? "one"
                    : isMillions ? "many"
                    : "other";
            case "nb" or "no" or "bg" or "el" or "hu" or "tr":
                return isOne && isWhole ? "one" : "other";
            case "da":
                return isOne || isZero && !isWhole ? "one" : "other";
            case "hi":
                return isZero || isOne && isWhole ? "one" : "other";
            case "he":
                return isOne && isPlain || isZero && !isPlain ? "one"
                    : last == 2 && !isLong && isPlain ? "two"
                    : "other";
            case "cs" or "sk":
                return !isPlain ? "many"
                    : isOne ? "one"
                    : last is >= 2 and <= 4 && !isLong ? "few"
                    : "other";
            case "ro":
                return isOne && isPlain ? "one"
                    : !isPlain || isZero || hundred is >= 1 and <= 19 ? "few"
                    : "other";
            case "pl":
                return !isPlain ? "other"
                    : isOne ? "one"
                    : ten is >= 2 and <= 4 && !isTeen ? "few"
                    : "many";
            case "ru" or "uk":
                return !isPlain ? "other"
                    : ten == 1 && !isTeen ? "one"
                    : ten is >= 2 and <= 4 && !isTeen ? "few"
                    : "many";
            case "hr":
                if (!isPlain)
                {
                    int shown = int.Parse(fraction.AsSpan(Math.Max(0, fraction.Length - 2)), CultureInfo.InvariantCulture);
                    (ten, isTeen) = (shown % 10, fraction.Length > 1 && shown is >= 11 and <= 14);
                }
                return ten == 1 && !isTeen ? "one"
                    : ten is >= 2 and <= 4 && !isTeen ? "few"
                    : "other";
            default:
                return isOne && isPlain ? "one" : "other";
        }
    }

    private static string Ordinal(string language, int last, bool isLong)
    {
        int ten = last % 10;
        int hundred = last % 100;
        return language switch
        {
            "en" => (ten, hundred) switch
            {
                (1, not 11) => "one",
                (2, not 12) => "two",
                (3, not 13) => "few",
                _ => "other",
            },
            "it" => !isLong && last is 8 or 11 or 80 or 800 ? "many" : "other",
            "sv" => ten is 1 or 2 && hundred is not (11 or 12) ? "one" : "other",
            "fr" or "vi" or "ro" => !isLong && last == 1 ? "one" : "other",
            "hu" => !isLong && last is 1 or 5 ? "one" : "other",
            "uk" => ten == 3 && hundred != 13 ? "few" : "other",
            "hi" when !isLong => last switch
            {
                1 => "one",
                2 or 3 => "two",
                4 => "few",
                6 => "many",
                _ => "other",
            },
            _ => "other",
        };
    }
}
