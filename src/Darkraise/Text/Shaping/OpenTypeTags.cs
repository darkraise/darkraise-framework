// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-tag.cc
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping;

// The OpenType script and language system tags of an ISO 15924 script and a BCP 47 language, in the order a font's
// lists are searched.
internal static partial class OpenTypeTags
{
    public const int MaxTagsPerScript = 3;
    public const int MaxTagsPerLanguage = 3;

    public const uint DefaultScript = 0x44464C54; // 'DFLT'
    public const uint DefaultLanguage = 0x64666C74; // 'dflt'
    public const uint LatinScript = 0x6C61746E; // 'latn'
    public const uint MathScript = 0x6D617468; // 'math'

    // HarfBuzz keeps at most 63 characters of a language (hb_language_from_string's buffer).
    private const int MaxLanguageLength = 63;

    // hb_tag_from_string: up to four characters, padded with spaces.
    public static uint FromString(ReadOnlySpan<char> text)
    {
        uint tag = 0;
        for (int i = 0; i < 4; i++)
        {
            tag = (tag << 8) | (i < text.Length ? (byte)text[i] : (byte)' ');
        }

        return tag;
    }

    public static string ToString(uint tag) =>
        string.Create(
            4,
            tag,
            static (span, value) =>
            {
                for (int i = 0; i < 4; i++)
                {
                    span[i] = (char)((value >> (24 - (8 * i))) & 0xFF);
                }
            }
        );

    // hb_language_from_string: lower case, '_' read as '-', cut at the first other character; null for nothing left.
    public static string? CanonicalLanguage(string? language)
    {
        if (string.IsNullOrEmpty(language))
        {
            return null;
        }

        int length = Math.Min(language.Length, MaxLanguageLength);
        Span<char> buffer = stackalloc char[length];
        int kept = 0;
        for (int i = 0; i < length; i++)
        {
            char c = language[i];
            char mapped = c switch
            {
                '-' or '_' => '-',
                >= 'A' and <= 'Z' => (char)(c + 32),
                >= 'a' and <= 'z' or >= '0' and <= '9' => c,
                _ => '\0',
            };
            if (mapped == '\0')
            {
                break;
            }

            buffer[kept++] = mapped;
        }

        return kept == 0 ? null : new string(buffer[..kept]);
    }

    // hb_ot_tags_from_script_and_language.
    public static void FromScriptAndLanguage(
        UnicodeScript script,
        string? language,
        Span<uint> scriptTags,
        out int scriptCount,
        Span<uint> languageTags,
        out int languageCount
    )
    {
        bool needsScript = true;
        scriptCount = scriptTags.Length;
        languageCount = languageTags.Length;
        if (language is null)
        {
            languageCount = 0;
        }
        else
        {
            int limit = -1;
            int privateUse = -1;
            if (language.Length >= 2 && language[0] == 'x' && language[1] == '-')
            {
                privateUse = 0;
            }
            else
            {
                int s;
                for (s = 1; s < language.Length; s++)
                {
                    if (language[s - 1] == '-' && At(language, s + 1) == '-')
                    {
                        if (language[s] == 'x')
                        {
                            privateUse = s;
                            if (limit < 0)
                            {
                                limit = s - 1;
                            }

                            break;
                        }

                        if (limit < 0)
                        {
                            limit = s - 1;
                        }
                    }
                }

                if (limit < 0)
                {
                    limit = Math.Max(s, language.Length);
                }
            }

            needsScript = !ParsePrivateUseSubtag(language, privateUse, ref scriptCount, scriptTags, "-hbsc", lower: true);
            bool needsLanguage = !ParsePrivateUseSubtag(
                language,
                privateUse,
                ref languageCount,
                languageTags,
                "-hbot",
                lower: false
            );
            if (needsLanguage && languageCount > 0)
            {
                FromLanguage(language, limit < 0 ? 0 : limit, languageTags, ref languageCount);
            }
        }

        if (needsScript && scriptCount > 0)
        {
            AllFromScript(script, scriptTags, ref scriptCount);
        }
    }

    // hb_ot_tag_to_script's inverse of the new tags, used by the shaper choice.
    private static uint NewTagFromScript(UnicodeScript script) =>
        script switch
        {
            UnicodeScript.Bengali => 0x626E6732, // bng2
            UnicodeScript.Devanagari => 0x64657632, // dev2
            UnicodeScript.Gujarati => 0x676A7232, // gjr2
            UnicodeScript.Gurmukhi => 0x67757232, // gur2
            UnicodeScript.Kannada => 0x6B6E6432, // knd2
            UnicodeScript.Malayalam => 0x6D6C6D32, // mlm2
            UnicodeScript.Oriya => 0x6F727932, // ory2
            UnicodeScript.Tamil => 0x746D6C32, // tml2
            UnicodeScript.Telugu => 0x74656C32, // tel2
            UnicodeScript.Myanmar => 0x6D796D32, // mym2
            _ => DefaultScript,
        };

    private static uint OldTagFromScript(UnicodeScript script) =>
        (uint)script switch
        {
            0 => DefaultScript,
            0x5A6D7468 => MathScript, // Zmth
            // Katakana and Hiragana both map to 'kana'; trailing spaces stay, unlike ISO 15924.
            0x48697261 => 0x6B616E61, // Hira
            0x4C616F6F => 0x6C616F20, // Laoo
            0x59696969 => 0x79692020, // Yiii
            0x4E6B6F6F => 0x6E6B6F20, // Nkoo
            0x56616969 => 0x76616920, // Vaii
            // Otherwise the first letter lower-cased.
            uint tag => tag | 0x20000000,
        };

    // hb_ot_all_tags_from_script.
    private static void AllFromScript(UnicodeScript script, Span<uint> tags, ref int count)
    {
        int i = 0;
        uint newTag = NewTagFromScript(script);
        if (newTag != DefaultScript)
        {
            // Myanmar maps to 'mym2', and there is no 'mym3'.
            if (newTag != 0x6D796D32)
            {
                tags[i++] = newTag | '3';
            }

            if (count > i)
            {
                tags[i++] = newTag;
            }
        }

        if (count > i)
        {
            uint oldTag = OldTagFromScript(script);
            if (oldTag != DefaultScript)
            {
                tags[i++] = oldTag;
            }
        }

        count = i;
    }

    // hb_ot_tags_from_language.
    private static void FromLanguage(string language, int limit, Span<uint> tags, ref int count)
    {
        // Matches of several subtags first.
        if (TryComplexLanguage(language, limit, tags, ref count))
        {
            return;
        }

        // A language matching the first component.
        int start = 0;
        int s = language.IndexOf('-', StringComparison.Ordinal);
        if (s >= 0 && limit >= 6)
        {
            int extlangEnd = language.IndexOf('-', s + 1);

            // An extended language subtag, when there is one.
            int extlangLength = extlangEnd >= 0 ? extlangEnd - s - 1 : language.Length - (s + 1);
            if (extlangLength == 3 && char.IsAsciiLetter(At(language, s + 1)))
            {
                start = s + 1;
            }
        }

        int dash = language.IndexOf('-', start);
        int firstLength = dash >= 0 ? dash - start : limit - start;
        ReadOnlySpan<uint> table = firstLength switch
        {
            2 => TwoLetterLanguages,
            3 => ThreeLetterLanguages,
            _ => [],
        };

        uint languageTag = FromString(language.AsSpan(start, Math.Max(0, Math.Min(firstLength, language.Length - start))));
        int entries = table.Length / 2;
        int low = 0;
        int high = entries - 1;
        while (low <= high)
        {
            int middle = (low + high) >>> 1;
            uint found = table[2 * middle];
            if (languageTag < found)
            {
                high = middle - 1;
            }
            else if (languageTag > found)
            {
                low = middle + 1;
            }
            else
            {
                int index = middle;
                while (index != 0 && table[2 * index] == table[2 * (index - 1)])
                {
                    index--;
                }

                int i;
                for (
                    i = 0;
                    i < count
                        && index + i < entries
                        && table[(2 * (index + i)) + 1] != 0
                        && table[2 * (index + i)] == table[2 * index];
                    i++
                )
                {
                    tags[i] = table[(2 * (index + i)) + 1];
                }

                count = i;
                return;
            }
        }

        if (s < 0)
        {
            s = language.Length;
        }

        if (s - start == 3)
        {
            // Taken as ISO 639-3 and upper-cased.
            tags[0] = FromString(language.AsSpan(start, 3)) & ~0x20202000u;
            count = 1;
            return;
        }

        count = 0;
    }

    // parse_private_use_subtag: "-hbsc" and "-hbot" give a script or language tag directly, as four characters or eight
    // hexadecimal digits.
    private static bool ParsePrivateUseSubtag(
        string language,
        int privateUse,
        ref int count,
        Span<uint> tags,
        string prefix,
        bool lower
    )
    {
        if (privateUse < 0 || count == 0)
        {
            return false;
        }

        int s = language.IndexOf(prefix, privateUse, StringComparison.Ordinal);
        if (s < 0)
        {
            return false;
        }

        s += prefix.Length;
        Span<byte> tag = stackalloc byte[4];
        int i;
        if (At(language, s) == '-')
        {
            s++;
            for (i = 0; i < 8 && char.IsAsciiHexDigit(At(language, s + i)); i++)
            {
                int digit = Convert.ToInt32(At(language, s + i).ToString(), 16);
                tag[i / 2] = (byte)(i % 2 == 0 ? digit << 4 : tag[i / 2] + digit);
            }

            if (i != 8)
            {
                return false;
            }
        }
        else
        {
            for (i = 0; i < 4 && char.IsAsciiLetterOrDigit(At(language, s + i)); i++)
            {
                char c = At(language, s + i);
                tag[i] = (byte)(lower ? char.ToLowerInvariant(c) : char.ToUpperInvariant(c));
            }

            if (i == 0)
            {
                return false;
            }

            for (; i < 4; i++)
            {
                tag[i] = (byte)' ';
            }
        }

        uint value = ((uint)tag[0] << 24) | ((uint)tag[1] << 16) | ((uint)tag[2] << 8) | tag[3];
        if ((value & 0xDFDFDFDF) == DefaultScript)
        {
            value ^= ~0xDFDFDFDFu;
        }

        tags[0] = value;
        count = 1;
        return true;
    }

    private static char At(string text, int index) => (uint)index < (uint)text.Length ? text[index] : '\0';

    private static bool Found(Span<uint> tags, ref int count, params ReadOnlySpan<uint> found)
    {
        int i;
        for (i = 0; i < found.Length && i < count; i++)
        {
            tags[i] = found[i];
        }

        count = i;
        return true;
    }

    // subtag_matches: the subtag occurs before limit and is not followed by a letter or digit.
    private static bool SubtagMatches(string language, int from, int limit, string subtag)
    {
        if (limit - from < subtag.Length)
        {
            return false;
        }

        while (true)
        {
            int s = language.IndexOf(subtag, from, StringComparison.Ordinal);
            if (s < 0 || s >= limit)
            {
                return false;
            }

            if (!char.IsAsciiLetterOrDigit(At(language, s + subtag.Length)))
            {
                return true;
            }

            from = s + subtag.Length;
        }
    }

    // lang_matches: the text at from starts with spec, followed by its end or a dash.
    private static bool LanguageMatches(string language, int from, int limit, string spec) =>
        limit - from >= spec.Length && StartsWithAt(language, from, spec) && At(language, from + spec.Length) is '\0' or '-';

    private static bool StartsWithAt(string language, int from, string prefix) =>
        from <= language.Length && language.AsSpan(from).StartsWith(prefix, StringComparison.Ordinal);

    private static bool EqualsAt(string language, int from, string rest) =>
        from <= language.Length && language.AsSpan(from).SequenceEqual(rest);
}
