using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Text.Shaping;

/// <summary>
/// An OpenType feature turned on, off or to a value over part of the text, such as <c>liga</c> off or <c>aalt</c>
/// set to 2.
/// </summary>
public readonly record struct FontFeature
{
    /// <summary>The <see cref="End"/> of a feature that runs to the end of the text.</summary>
    public const int GlobalEnd = int.MaxValue;

    // CSS's font-feature-settings items and HarfBuzz's strings are short; a longer one is refused unread.
    private const int MaxStringLength = 128;

    /// <summary>Creates a feature.</summary>
    /// <param name="tag">One to four printable ASCII characters, padded with spaces to four.</param>
    /// <param name="value">0 turns the feature off, 1 on; a larger value picks an alternate.</param>
    /// <param name="start">The UTF-16 index, in the text given to the shaper, where it starts applying.</param>
    /// <param name="end">The UTF-16 index where it stops; <see cref="GlobalEnd"/> for the end of the text.</param>
    /// <exception cref="ArgumentException"><paramref name="tag"/> is not one to four printable ASCII characters.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="start"/> is negative or past <paramref name="end"/>.</exception>
    public FontFeature(string tag, uint value = 1, int start = 0, int end = GlobalEnd)
    {
        ArgumentNullException.ThrowIfNull(tag);
        if (!IsTag(tag))
        {
            throw new ArgumentException("A feature tag is one to four printable ASCII characters.", nameof(tag));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(start, end);
        Tag = tag.PadRight(4);
        Value = value;
        Start = start;
        End = end;
    }

    /// <summary>The four-character tag, such as <c>liga</c>.</summary>
    public string Tag { get; }

    /// <summary>0 for off, 1 for on, or the alternate to pick.</summary>
    public uint Value { get; }

    /// <summary>The UTF-16 index where the feature starts applying.</summary>
    public int Start { get; }

    /// <summary>The UTF-16 index where it stops, or <see cref="GlobalEnd"/>.</summary>
    public int End { get; }

    /// <summary>Whether the feature applies to the whole text.</summary>
    public bool IsGlobal => Start == 0 && End == GlobalEnd;

    internal uint TagValue => OpenTypeTags.FromString(Tag);

    /// <summary>
    /// Reads a feature as HarfBuzz's <c>hb_feature_from_string</c> does: <c>kern</c>, <c>+kern</c>, <c>-liga</c>,
    /// <c>aalt=2</c>, <c>liga=off</c>, <c>"liga" 0</c> (CSS), and an optional range such as <c>kern[3:5]</c>.
    /// </summary>
    /// <param name="text">The string, at most 128 characters.</param>
    /// <returns>The feature.</returns>
    /// <exception cref="FormatException">The string is not a feature, or is longer than 128 characters.</exception>
    public static FontFeature Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text, out FontFeature feature)
            ? feature
            : throw new FormatException("The string is not a font feature such as \"liga=0\".");
    }

    /// <summary>Reads a feature as <see cref="Parse"/> does, from untrusted text.</summary>
    /// <param name="text">The string.</param>
    /// <param name="feature">Receives the feature, or the default.</param>
    /// <returns>False for anything but a feature of at most 128 characters.</returns>
    public static bool TryParse([NotNullWhen(true)] string? text, out FontFeature feature)
    {
        feature = default;
        if (text is null || text.Length > MaxStringLength)
        {
            return false;
        }

        var parser = new FeatureParser(text);
        if (!parser.TryReadFeature(out string? tag, out uint value, out int start, out int end))
        {
            return false;
        }

        feature = new FontFeature(tag, value, start, end);
        return true;
    }

    internal static bool IsTag(string tag)
    {
        if (tag.Length is < 1 or > 4)
        {
            return false;
        }

        foreach (char c in tag)
        {
            if (c is < ' ' or > '~')
            {
                return false;
            }
        }

        return true;
    }

    // hb-common.cc's parse_one_feature.
    private ref struct FeatureParser(ReadOnlySpan<char> text)
    {
        private readonly ReadOnlySpan<char> _text = text;
        private int _at;

        public bool TryReadFeature([NotNullWhen(true)] out string? tag, out uint value, out int start, out int end)
        {
            tag = null;
            start = 0;
            end = GlobalEnd;
            value = Char('-') ? 0u : 1u;
            if (value == 1)
            {
                Char('+');
            }

            if (!TryReadTag(out tag) || !TryReadIndices(ref start, ref end))
            {
                return false;
            }

            bool hadEqual = Char('=');
            bool hadValue = TryReadInt(out int number) || TryReadBool(out number);
            if (hadValue)
            {
                value = unchecked((uint)number);
            }

            if (hadEqual && !hadValue)
            {
                return false;
            }

            SkipSpace();
            return _at == _text.Length && start <= end;
        }

        private bool TryReadTag([NotNullWhen(true)] out string? tag)
        {
            tag = null;
            SkipSpace();
            char quote = '\0';
            if (_at < _text.Length && _text[_at] is '\'' or '"')
            {
                quote = _text[_at];
                _at++;
            }

            int first = _at;
            while (_at < _text.Length && _text[_at] != ' ' && _text[_at] != '=' && _text[_at] != '[' && _text[_at] != quote)
            {
                _at++;
            }

            int length = _at - first;
            if (length is 0 or > 4)
            {
                return false;
            }

            string candidate = _text.Slice(first, length).ToString();
            if (!IsTag(candidate))
            {
                return false;
            }

            if (quote != '\0')
            {
                // CSS quotes exactly four characters.
                if (length != 4 || _at == _text.Length || _text[_at] != quote)
                {
                    return false;
                }

                _at++;
            }

            tag = candidate;
            return true;
        }

        private bool TryReadIndices(ref int start, ref int end)
        {
            if (!Char('['))
            {
                return true;
            }

            bool hasStart = TryReadInt(out int first);
            if (hasStart)
            {
                start = Index(first);
            }

            if (Char(':') || Char(';'))
            {
                if (TryReadInt(out int last))
                {
                    end = Index(last);
                }
            }
            else if (hasStart)
            {
                end = start == GlobalEnd ? GlobalEnd : start + 1;
            }

            return Char(']');
        }

        // HarfBuzz reads indices as int and keeps them unsigned, so -1 is the largest index: the end of the text.
        private static int Index(int value) => value < 0 ? GlobalEnd : value;

        private bool TryReadInt(out int value)
        {
            value = 0;
            int at = _at;
            while (at < _text.Length && IsSpace(_text[at]))
            {
                at++;
            }

            bool negative = false;
            if (at < _text.Length && _text[at] is '+' or '-')
            {
                negative = _text[at] == '-';
                at++;
            }

            int digits = at;
            long number = 0;
            while (at < _text.Length && char.IsAsciiDigit(_text[at]))
            {
                number = (number * 10) + (_text[at] - '0');
                if (number > (long)int.MaxValue + 1)
                {
                    return false;
                }

                at++;
            }

            if (at == digits)
            {
                return false;
            }

            number = negative ? -number : number;
            if (number > int.MaxValue)
            {
                return false;
            }

            value = (int)number;
            _at = at;
            return true;
        }

        private bool TryReadBool(out int value)
        {
            value = 0;
            SkipSpace();
            int first = _at;
            while (_at < _text.Length && char.IsAsciiLetter(_text[_at]))
            {
                _at++;
            }

            ReadOnlySpan<char> word = _text[first.._at];
            if (word.Equals("on", StringComparison.OrdinalIgnoreCase))
            {
                value = 1;
                return true;
            }

            return word.Equals("off", StringComparison.OrdinalIgnoreCase);
        }

        private bool Char(char c)
        {
            SkipSpace();
            if (_at == _text.Length || _text[_at] != c)
            {
                return false;
            }

            _at++;
            return true;
        }

        private void SkipSpace()
        {
            while (_at < _text.Length && IsSpace(_text[_at]))
            {
                _at++;
            }
        }

        private static bool IsSpace(char c) => c is ' ' or '\t' or '\n' or '\v' or '\f' or '\r';
    }
}
