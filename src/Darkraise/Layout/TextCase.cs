using System.Buffers;
using System.Globalization;
using System.Text;

namespace Darkraise.Layout;

// The languages whose capitals and small letters are not everyone's.
internal enum CaseLanguage : byte
{
    None,

    // Turkish and Azerbaijani.
    Turkic,
    Greek,
    Lithuanian,
}

// The case mappings of text-transform, which go past the one-to-one invariant ones of .NET. One character may become
// several, or two become one: origins then holds the place in the text each character of the result comes from, and is
// null where every one kept its place.
internal static class TextCase
{
    // The characters .NET's mapping leaves alone, or gives one capital where Unicode has several (SpecialCasing.txt's
    // mappings without a condition), and those it maps where Chrome does not.
    private static readonly Dictionary<char, string> Uppers = AllUppers();
    private static readonly SearchValues<char> Special = SearchValues.Create(Uppers.Keys.ToArray());

    // The capitals whose small letter .NET's mapping misses, and those with another one in Turkish or Lithuanian.
    private static readonly SearchValues<char> SpecialLowers = SearchValues.Create("\u0130\u03A3\u212A");
    private static readonly SearchValues<char> LanguageLowers = SearchValues.Create("IJ\u00CC\u00CD\u0128\u012E");

    private const char Dialytika = '\u0308';
    private const char Tonos = '\u0301';
    private const char DotAbove = '\u0307';

    // The language a lang attribute names, by its first subtag.
    internal static CaseLanguage LanguageOf(string lang)
    {
        if (lang.Length < 2 || lang.Length > 2 && lang[2] is not ('-' or '_' or '@'))
            return CaseLanguage.None;
        return (char.ToLowerInvariant(lang[0]), char.ToLowerInvariant(lang[1])) switch
        {
            ('t', 'r') or ('a', 'z') => CaseLanguage.Turkic,
            ('e', 'l') => CaseLanguage.Greek,
            ('l', 't') => CaseLanguage.Lithuanian,
            _ => CaseLanguage.None,
        };
    }

    internal static string ToUpper(string text, CaseLanguage language, out int[]? origins)
    {
        if (language == CaseLanguage.Greek && text.AsSpan().ContainsAnyInRange('\u0370', '\u03FF'))
            return ToGreekUpper(text, out origins);
        origins = null;
        if (language == CaseLanguage.Turkic)
            text = text.Replace('i', '\u0130');
        string simple = text.ToUpperInvariant();
        // Lithuanian writes the dot of a small letter that has an accent above it, and drops it from the capital.
        bool dots = language == CaseLanguage.Lithuanian && text.Contains(DotAbove);
        if (!dots && !text.AsSpan().ContainsAny(Special))
            return simple;
        var result = new Mapping(text.Length);
        for (int i = 0; i < text.Length; i++)
            if (!dots || text[i] != DotAbove || i == 0 || text[i - 1] is not ('i' or 'j' or '\u012F'))
                AddUpper(result, text, simple, i);
        return result.Finish(out origins);
    }

    internal static string ToLower(string text, CaseLanguage language, out int[]? origins)
    {
        origins = null;
        string simple = text.ToLowerInvariant();
        bool byLanguage = language is CaseLanguage.Turkic or CaseLanguage.Lithuanian && text.AsSpan().ContainsAny(LanguageLowers);
        if (!byLanguage && !text.AsSpan().ContainsAny(SpecialLowers))
            return simple;
        var result = new Mapping(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char next = i + 1 < text.Length ? text[i + 1] : '\0';
            string? lower = (text[i], language) switch
            {
                ('I', CaseLanguage.Turkic) => next == DotAbove ? "i" : "\u0131",
                ('\u0130', CaseLanguage.Turkic) => "i",
                ('\u0130', _) => "i\u0307",
                ('\u03A3', _) => IsBesideCased(text, i, -1) && !IsBesideCased(text, i, 1) ? "\u03C2" : "\u03C3",
                ('\u212A', _) => "k",
                ('\u00CC', CaseLanguage.Lithuanian) => "i\u0307\u0300",
                ('\u00CD', CaseLanguage.Lithuanian) => "i\u0307\u0301",
                ('\u0128', CaseLanguage.Lithuanian) => "i\u0307\u0303",
                ('I' or 'J' or '\u012E', CaseLanguage.Lithuanian) when next is >= '\u0300' and <= '\u0314' =>
                    $"{simple[i]}{DotAbove}",
                _ => null,
            };
            if (lower is null)
                result.Add(simple[i], i);
            else
                result.Add(lower, i);
            // The small letter has the dot already.
            if (language == CaseLanguage.Turkic && text[i] == 'I' && next == DotAbove)
                i++;
        }
        return result.Finish(out origins);
    }

    // The first letter of each word in capitals, whatever the language. Before is the character in front of the text, which
    // may stand in the middle of a word, or NUL: as in Chrome, all that is seen of what comes before.
    internal static string Capitalize(string text, char before)
    {
        var words = new WordScan();
        if (before != '\0')
            words.Next([before], 0);
        char[]? result = null;
        for (int i = 0; i < text.Length; i += Characters.LengthAt(text, i))
            if (words.Next(text, i) == WordPlace.Start && char.IsLetter(text[i]) && ToTitle(text[i]) != text[i])
                (result ??= text.ToCharArray())[i] = ToTitle(text[i]);
        return result is null ? text : new string(result);
    }

    // The first letter of a word as Chrome capitalizes it: by the one-to-one title case, which has none for the sharp s
    // and the ligatures.
    internal static char ToTitle(char c) =>
        c switch
        {
            '\u0131' => 'I',
            '\u017F' => 'S',
            >= '\u01C4' and <= '\u01C6' => '\u01C5',
            >= '\u01C7' and <= '\u01C9' => '\u01C8',
            >= '\u01CA' and <= '\u01CC' => '\u01CB',
            >= '\u01F1' and <= '\u01F3' => '\u01F2',
            // Georgian has capitals for whole words only.
            >= '\u10D0' and <= '\u10FF' => c,
            _ => char.ToUpperInvariant(c),
        };

    // Modern Greek in capitals, as ICU writes it: without accents, but for the word of the one letter U+03AE ("or"). An iota
    // or upsilon after a vowel that lost its accent gets a dialytika, since the accent told that the two are read apart. The
    // breathings and accents of ancient Greek (U+1F00 to U+1FFF) stay.
    private static string ToGreekUpper(string text, out int[]? origins)
    {
        string simple = text.ToUpperInvariant();
        var result = new Mapping(text.Length);
        bool afterAccent = false;
        for (int i = 0; i < text.Length; )
        {
            int start = i++;
            if (text[start] is < '\u0370' or > '\u03FF')
            {
                AddUpper(result, text, simple, start);
                afterAccent = false;
                continue;
            }
            (char capital, bool accent, bool dialytika) = text[start] switch
            {
                '\u0386' or '\u03AC' => ('\u0391', true, false),
                '\u0388' or '\u03AD' => ('\u0395', true, false),
                '\u0389' or '\u03AE' => ('\u0397', true, false),
                '\u038A' or '\u03AF' => ('\u0399', true, false),
                '\u038C' or '\u03CC' => ('\u039F', true, false),
                '\u038E' or '\u03CD' => ('\u03A5', true, false),
                '\u038F' or '\u03CE' => ('\u03A9', true, false),
                '\u0390' => ('\u0399', true, true),
                '\u03B0' => ('\u03A5', true, true),
                '\u03AA' or '\u03CA' => ('\u0399', false, true),
                '\u03AB' or '\u03CB' => ('\u03A5', false, true),
                _ => (simple[start], false, false),
            };
            bool takesDialytika = capital is '\u0399' or '\u03A5';
            dialytika |= afterAccent && takesDialytika;
            for (; i < text.Length && (text[i] == Tonos || text[i] == Dialytika && takesDialytika); i++)
            {
                accent |= text[i] == Tonos;
                dialytika |= text[i] == Dialytika;
            }
            afterAccent = accent && !dialytika && "\u0391\u0395\u0397\u0399\u039F\u03A5\u03A9".Contains(capital);
            if (dialytika)
                capital = capital == '\u0399' ? '\u03AA' : '\u03AB';
            else if (accent && capital == '\u0397' && !IsBesideCased(text, start, -1) && !IsBesideCased(text, i - 1, 1))
                capital = '\u0389';
            result.Add(capital, start);
        }
        return result.Finish(out origins);
    }

    private static void AddUpper(Mapping result, string text, string simple, int i)
    {
        if (Uppers.TryGetValue(text[i], out string? upper))
            result.Add(upper, i);
        else
            result.Add(simple[i], i);
    }

    // Whether a letter with a case stands before or after a place, apart from marks and apostrophes, which are passed over:
    // on both sides, what Unicode's Final_Sigma asks.
    private static bool IsBesideCased(string text, int i, int step)
    {
        do i += step;
        while (i >= 0 && i < text.Length && IsCaseIgnorable(text[i]));
        return i >= 0 && i < text.Length && IsCased(text[i]);
    }

    private static bool IsCased(char c) =>
        c is '\u00AA' or '\u00BA'
        || char.GetUnicodeCategory(c)
            is UnicodeCategory.UppercaseLetter
                or UnicodeCategory.LowercaseLetter
                or UnicodeCategory.TitlecaseLetter;

    private static bool IsCaseIgnorable(char c) =>
        c is '\'' or '.' or ':' or '\u00B7' or '\u2018' or '\u2019' or '\u2024' or '\u2027'
        || char.GetUnicodeCategory(c)
            is UnicodeCategory.NonSpacingMark
                or UnicodeCategory.EnclosingMark
                or UnicodeCategory.Format
                or UnicodeCategory.ModifierLetter
                or UnicodeCategory.ModifierSymbol;

    // A text made part by part, with the place each part comes from.
    private readonly struct Mapping(int length)
    {
        private readonly StringBuilder _text = new(length);
        private readonly List<int> _places = new(length);

        internal void Add(char c, int place)
        {
            _text.Append(c);
            _places.Add(place);
        }

        internal void Add(string part, int place)
        {
            _text.Append(part);
            foreach (char _ in part)
                _places.Add(place);
        }

        internal string Finish(out int[]? places)
        {
            places = [.. _places];
            return _text.ToString();
        }
    }

    private static Dictionary<char, string> AllUppers()
    {
        var uppers = new Dictionary<char, string>
        {
            ['\u0131'] = "I",
            ['\u017F'] = "S",
            ['\u00DF'] = "SS",
            ['\u0149'] = "\u02BCN",
            ['\u01F0'] = "J\u030C",
            ['\u0390'] = "\u0399\u0308\u0301",
            ['\u03B0'] = "\u03A5\u0308\u0301",
            ['\u0587'] = "\u0535\u0552",
            ['\u1E96'] = "H\u0331",
            ['\u1E97'] = "T\u0308",
            ['\u1E98'] = "W\u030A",
            ['\u1E99'] = "Y\u030A",
            ['\u1E9A'] = "A\u02BE",
            ['\u1F50'] = "\u03A5\u0313",
            ['\u1F52'] = "\u03A5\u0313\u0300",
            ['\u1F54'] = "\u03A5\u0313\u0301",
            ['\u1F56'] = "\u03A5\u0313\u0342",
            ['\u1FB2'] = "\u1FBA\u0399",
            ['\u1FB3'] = "\u0391\u0399",
            ['\u1FB4'] = "\u0386\u0399",
            ['\u1FB6'] = "\u0391\u0342",
            ['\u1FB7'] = "\u0391\u0342\u0399",
            ['\u1FBC'] = "\u0391\u0399",
            ['\u1FC2'] = "\u1FCA\u0399",
            ['\u1FC3'] = "\u0397\u0399",
            ['\u1FC4'] = "\u0389\u0399",
            ['\u1FC6'] = "\u0397\u0342",
            ['\u1FC7'] = "\u0397\u0342\u0399",
            ['\u1FCC'] = "\u0397\u0399",
            ['\u1FD2'] = "\u0399\u0308\u0300",
            ['\u1FD3'] = "\u0399\u0308\u0301",
            ['\u1FD6'] = "\u0399\u0342",
            ['\u1FD7'] = "\u0399\u0308\u0342",
            ['\u1FE2'] = "\u03A5\u0308\u0300",
            ['\u1FE3'] = "\u03A5\u0308\u0301",
            ['\u1FE4'] = "\u03A1\u0313",
            ['\u1FE6'] = "\u03A5\u0342",
            ['\u1FE7'] = "\u03A5\u0308\u0342",
            ['\u1FF2'] = "\u1FFA\u0399",
            ['\u1FF3'] = "\u03A9\u0399",
            ['\u1FF4'] = "\u038F\u0399",
            ['\u1FF6'] = "\u03A9\u0342",
            ['\u1FF7'] = "\u03A9\u0342\u0399",
            ['\u1FFC'] = "\u03A9\u0399",
            ['\uFB00'] = "FF",
            ['\uFB01'] = "FI",
            ['\uFB02'] = "FL",
            ['\uFB03'] = "FFI",
            ['\uFB04'] = "FFL",
            ['\uFB05'] = "ST",
            ['\uFB06'] = "ST",
            ['\uFB13'] = "\u0544\u0546",
            ['\uFB14'] = "\u0544\u0535",
            ['\uFB15'] = "\u0544\u053B",
            ['\uFB16'] = "\u054E\u0546",
            ['\uFB17'] = "\u0544\u053D",
        };
        // U+1F80 to U+1FAF, vowels with breathings and an iota below: the capital vowel and a capital iota.
        ReadOnlySpan<char> capitals = ['\u1F08', '\u1F28', '\u1F68'];
        for (int i = 0; i < 48; i++)
            uppers[(char)(0x1F80 + i)] = $"{(char)(capitals[i / 16] + i % 8)}\u0399";
        // Georgian: Chrome keeps its letters, whose capitals (U+1C90 to U+1CBF) many fonts lack.
        for (char c = '\u10D0'; c <= '\u10FF'; c++)
            uppers[c] = c.ToString();
        return uppers;
    }
}
