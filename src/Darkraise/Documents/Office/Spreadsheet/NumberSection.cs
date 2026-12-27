using System.Globalization;
using System.Text;

namespace Darkraise.Documents.Office.Spreadsheet;

/// <summary>One of the parts of a number format that <c>;</c> separates.</summary>
internal sealed class NumberSection
{
    private static readonly string[] s_colors = ["black", "blue", "cyan", "green", "magenta", "red", "white", "yellow"];

    private readonly List<Token> _tokens = [];
    private (string Operator, double Limit)? _condition;
    private bool _groups;
    private int _scale;
    private bool _isTwelveHours;

    private NumberSection() { }

    internal bool IsDate { get; private set; }

    /// <summary>Whether it counts hours, minutes or seconds on.</summary>
    internal bool IsDuration { get; private set; }

    internal bool HasText { get; private set; }

    /// <summary>How many digits of a second's fraction are shown.</summary>
    internal int FractionDigits { get; private set; }

    internal bool HasCondition => _condition is not null;

    /// <summary>Whether its condition is that of negative numbers, which are then shown without their sign.</summary>
    internal bool IsForNegative => _condition is ("<", 0);

    internal static List<NumberSection> ParseAll(string code)
    {
        var sections = new List<NumberSection>();
        int at = 0;
        do sections.Add(Parse(code, ref at));
        while (at++ < code.Length);
        return sections;
    }

    private static NumberSection Parse(string code, ref int at)
    {
        var section = new NumberSection();
        List<Token> tokens = section._tokens;
        for (; at < code.Length && code[at] != ';'; at++)
        {
            char letter = code[at];
            char next = at + 1 < code.Length ? code[at + 1] : '\0';
            switch (letter)
            {
                case '"':
                    int end = code.IndexOf('"', at + 1);
                    end = end < 0 ? code.Length : end;
                    tokens.Add(new Token(TokenKind.Literal, code[(at + 1)..end]));
                    at = Math.Min(end, code.Length - 1);
                    break;
                case '\\' when next != '\0':
                    tokens.Add(new Token(TokenKind.Literal, next.ToString()));
                    at++;
                    break;
                // As wide as the letter.
                case '_' when next != '\0':
                    tokens.Add(new Token(TokenKind.Literal, " "));
                    at++;
                    break;
                // Repeated until the cell is full, which a text has no width for.
                case '*' when next != '\0':
                    at++;
                    break;
                case '[' when code.IndexOf(']', at) is > 0 and var close:
                    section.ReadBracket(code[(at + 1)..close]);
                    at = close;
                    break;
                case '@':
                    section.HasText = true;
                    tokens.Add(new Token(TokenKind.Text, "@"));
                    break;
                case '0' or '#' or '?':
                    tokens.Add(new Token(TokenKind.Digit, letter.ToString()));
                    break;
                case '.' when section.IsDate && next == '0':
                    int zeros = 1;
                    while (at + zeros + 1 < code.Length && code[at + zeros + 1] == '0')
                        zeros++;
                    tokens.Add(new Token(TokenKind.SecondFraction, new string('0', Math.Min(zeros, 3))));
                    section.FractionDigits = Math.Max(section.FractionDigits, Math.Min(zeros, 3));
                    at += zeros;
                    break;
                case '.':
                    tokens.Add(new Token(TokenKind.Point, "."));
                    break;
                case ',' or '%' or '/':
                    tokens.Add(
                        new Token(
                            letter switch
                            {
                                ',' => TokenKind.Comma,
                                '%' => TokenKind.Percent,
                                _ => TokenKind.Slash,
                            },
                            letter.ToString()
                        )
                    );
                    break;
                // The calendar of the West or of Islam; all dates are shown in that of the West.
                case 'B' or 'b' when next is '1' or '2':
                    section.IsDate = true;
                    at++;
                    break;
                case 'E' or 'e' when next is '+' or '-' && tokens.Exists(token => token.Kind is TokenKind.Digit):
                    tokens.Add(new Token(TokenKind.Exponent, next.ToString()));
                    at++;
                    break;
                case 'G' or 'g' when Is(code, at, "General"):
                    tokens.Add(new Token(TokenKind.General, ""));
                    at += "General".Length - 1;
                    break;
                case 'A' or 'a' when Is(code, at, "AM/PM"):
                    section.AddDate(TokenKind.HalfDay, "AM/PM");
                    section._isTwelveHours = true;
                    at += "AM/PM".Length - 1;
                    break;
                case 'A' or 'a' when Is(code, at, "A/P"):
                    section.AddDate(TokenKind.HalfDay, "A/P");
                    section._isTwelveHours = true;
                    at += "A/P".Length - 1;
                    break;
                case 'y'
                or 'Y'
                or 'm'
                or 'M'
                or 'd'
                or 'D'
                or 'h'
                or 'H'
                or 's'
                or 'S'
                or 'e'
                or 'E'
                or 'b'
                or 'B'
                or 'g'
                or 'a'
                or 'A':
                    int length = 1;
                    while (at + length < code.Length && char.ToLowerInvariant(code[at + length]) == char.ToLowerInvariant(letter))
                        length++;
                    section.AddDateLetters(char.ToLowerInvariant(letter), code.Substring(at, length));
                    at += length - 1;
                    break;
                default:
                    tokens.Add(new Token(TokenKind.Literal, letter.ToString()));
                    break;
            }
        }

        if (section.IsDate)
            section.FindMinutes();
        else
            section.FindCommas();
        return section;
    }

    private static bool Is(string code, int at, string word) =>
        string.Compare(code, at, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) == 0;

    private void AddDate(TokenKind kind, string text)
    {
        IsDate = true;
        _tokens.Add(new Token(kind, text));
    }

    private void AddDateLetters(char letter, string text)
    {
        switch (letter)
        {
            case 'y' or 'e':
                AddDate(TokenKind.Year, letter == 'e' || text.Length > 2 ? "yyyy" : "yy");
                break;
            // The years of the Buddha.
            case 'b':
                AddDate(TokenKind.ThaiYear, text.Length > 2 ? "yyyy" : "yy");
                break;
            case 'm':
                AddDate(TokenKind.Month, text);
                break;
            case 'd':
                AddDate(TokenKind.Day, text);
                break;
            // The Japanese and Chinese letters for the day of the week.
            case 'a' when text.Length >= 3:
                AddDate(TokenKind.Day, text.Length == 3 ? "ddd" : "dddd");
                break;
            case 'h':
                AddDate(TokenKind.Hour, text);
                break;
            case 's':
                AddDate(TokenKind.Second, text);
                break;
            // The name of an era has no place in the calendar of the West.
            case 'g':
                IsDate = true;
                break;
            default:
                _tokens.Add(new Token(TokenKind.Literal, text));
                break;
        }
    }

    private void ReadBracket(string text)
    {
        if (text.Length == 0)
            return;
        string lower = text.ToLowerInvariant();
        if (text[0] == '$')
        {
            // A currency, and after a line the language of the format.
            int line = text.IndexOf('-', StringComparison.Ordinal);
            string currency = text[1..(line < 0 ? text.Length : line)];
            if (currency.Length > 0)
                _tokens.Add(new Token(TokenKind.Literal, currency));
        }
        else if (lower.Trim('h').Length == 0 || lower.Trim('m').Length == 0 || lower.Trim('s').Length == 0)
        {
            IsDuration = true;
            AddDate(
                lower[0] switch
                {
                    'h' => TokenKind.AllHours,
                    'm' => TokenKind.AllMinutes,
                    _ => TokenKind.AllSeconds,
                },
                lower
            );
        }
        else if (text[0] is '<' or '>' or '=')
        {
            int length = text.Length > 1 && text[1] is '=' or '>' ? 2 : 1;
            if (double.TryParse(text.AsSpan(length), NumberStyles.Float, CultureInfo.InvariantCulture, out double limit))
                _condition = (text[..length], limit);
        }
        else if (
            !s_colors.Contains(lower)
            && !lower.StartsWith("color", StringComparison.Ordinal)
            && !lower.StartsWith("dbnum", StringComparison.Ordinal)
        )
            _tokens.Add(new Token(TokenKind.Literal, $"[{text}]"));
    }

    /// <summary>Whether a number meets the condition; null without one.</summary>
    internal bool? Matches(double value) =>
        _condition switch
        {
            null => null,
            ("<", var limit) => value < limit,
            ("<=", var limit) => value <= limit,
            (">", var limit) => value > limit,
            (">=", var limit) => value >= limit,
            ("<>", var limit) => value != limit,
            (_, var limit) => value == limit,
        };

    // The letter m stands for minutes after hours and before seconds.
    private void FindMinutes()
    {
        TokenKind last = TokenKind.Literal;
        for (int i = 0; i < _tokens.Count; i++)
        {
            if (
                _tokens[i].Kind is TokenKind.Month
                && _tokens[i].Text.Length <= 2
                && (last is TokenKind.Hour or TokenKind.AllHours || IsBeforeSeconds(i))
            )
                _tokens[i] = _tokens[i] with { Kind = TokenKind.Minute };
            if (
                _tokens[i].Kind
                is not (TokenKind.Literal or TokenKind.Digit or TokenKind.Slash or TokenKind.Comma or TokenKind.Point)
            )
                last = _tokens[i].Kind;
        }

        bool IsBeforeSeconds(int from)
        {
            for (int i = from + 1; i < _tokens.Count; i++)
            {
                switch (_tokens[i].Kind)
                {
                    case TokenKind.Second or TokenKind.AllSeconds:
                        return true;
                    case TokenKind.Literal or TokenKind.Digit or TokenKind.Slash or TokenKind.Comma or TokenKind.Point:
                        continue;
                    default:
                        return false;
                }
            }

            return false;
        }
    }

    // A comma between digits groups them; one after the last divides by a thousand.
    private void FindCommas()
    {
        int last = _tokens.FindLastIndex(token => token.Kind is TokenKind.Digit);
        int first = _tokens.FindIndex(token => token.Kind is TokenKind.Digit);
        int point = _tokens.FindIndex(token => token.Kind is TokenKind.Point);
        int whole = point < 0 ? last : _tokens.FindLastIndex(point, token => token.Kind is TokenKind.Digit);
        bool followsDigit = false;
        for (int i = 0; i < _tokens.Count; i++)
        {
            if (_tokens[i].Kind is not TokenKind.Comma)
            {
                if (_tokens[i] is not { Kind: TokenKind.Literal, Text: "" })
                    followsDigit = _tokens[i].Kind is TokenKind.Digit or TokenKind.Point;
                continue;
            }

            if (first < 0 || i < first)
            {
                _tokens[i] = new Token(TokenKind.Literal, ",");
                continue;
            }

            if ((i > last && followsDigit) || (i > whole && i < point))
                _scale++;
            else if (i < whole)
                _groups = true;
            else if (i > last)
            {
                _tokens[i] = new Token(TokenKind.Literal, ",");
                followsDigit = false;
                continue;
            }

            _tokens[i] = new Token(TokenKind.Literal, "");
        }
    }

    internal string WriteText(string value)
    {
        var text = new StringBuilder();
        bool isWritten = false;
        foreach (Token token in _tokens)
        {
            if (token.Kind is not (TokenKind.Text or TokenKind.General))
                text.Append(token.Text);
            // A format may repeat the text, but not beyond what a cell can hold.
            else if (!isWritten || text.Length + value.Length <= MaxText)
            {
                text.Append(value);
                isWritten = true;
            }
        }

        return text.ToString();
    }

    internal void WriteNumber(StringBuilder text, double value)
    {
        int percents = _tokens.Count(token => token.Kind is TokenKind.Percent);
        DecimalDigits digits = DecimalDigits.Of(value).Shift(2 * percents - 3 * _scale);
        int slash = _tokens.FindIndex(token => token.Kind is TokenKind.Slash);
        if (slash > 0 && _tokens.FindLastIndex(slash, token => token.Kind is TokenKind.Digit) >= 0)
        {
            WriteFraction(text, digits.ToDouble(), slash);
            return;
        }

        int point = _tokens.FindIndex(token => token.Kind is TokenKind.Point);
        int exponent = _tokens.FindIndex(token => token.Kind is TokenKind.Exponent);
        int end = exponent < 0 ? _tokens.Count : exponent;
        int whole = point < 0 || point > end ? end : point;
        int places = CountDigits(whole, end);
        int power = 0;
        if (exponent >= 0)
        {
            // With several digits before the point the power goes in their number.
            int step = Math.Max(CountDigits(0, whole), 1);
            power = PowerOf(digits.Exponent, step);
            DecimalDigits rounded = digits.Shift(-power).Round(places);
            if (rounded.Exponent >= step)
                power += step;
            digits = digits.Shift(-power);
        }

        digits = digits.Round(places);
        WriteWhole(text, digits.Whole, 0, whole, _groups, value);
        if (point >= 0 && CountDigits(0, whole) == 0)
            text.Append(digits.Whole);
        string fraction = digits.Fraction;
        int at = 0;
        for (int i = whole; i < end; i++)
        {
            if (_tokens[i].Kind is not TokenKind.Digit)
                WriteOther(text, _tokens[i], value);
            else if (at < fraction.Length)
                text.Append(fraction[at++]);
            else
                WritePlace(text, _tokens[i].Text[0]);
        }

        if (exponent < 0)
            return;
        text.Append('E');
        if (power < 0)
            text.Append('-');
        else if (_tokens[exponent].Text == "+")
            text.Append('+');
        WriteWhole(
            text,
            power == 0 ? "" : Math.Abs(power).ToString(CultureInfo.InvariantCulture),
            exponent + 1,
            _tokens.Count,
            false
        );
    }

    private static int PowerOf(int exponent, int step) => (int)Math.Floor((double)exponent / step) * step;

    private int CountDigits(int from, int to) => _tokens.GetRange(from, to - from).Count(token => token.Kind is TokenKind.Digit);

    // Puts digits on the places from the right; those that find none go before the first.
    private void WriteWhole(StringBuilder text, string digits, int from, int to, bool groups, double value = 0)
    {
        int places = CountDigits(from, to);
        int left = places;
        for (int i = from; i < to; i++)
        {
            if (_tokens[i].Kind is not TokenKind.Digit)
            {
                WriteOther(text, _tokens[i], value);
                continue;
            }

            if (left == places)
            {
                for (int more = digits.Length; more > places; more--)
                    WriteDigit(digits[^more], more);
            }

            if (left <= digits.Length)
                WriteDigit(digits[^left], left);
            else if (_tokens[i].Text[0] == '0')
                WriteDigit('0', left);
            else
                WritePlace(text, _tokens[i].Text[0]);
            left--;
        }

        void WriteDigit(char digit, int place)
        {
            text.Append(digit);
            if (groups && place > 1 && place % 3 == 1)
                text.Append(',');
        }
    }

    private static void WritePlace(StringBuilder text, char place)
    {
        if (place != '#')
            text.Append(place == '0' ? '0' : ' ');
    }

    private static void WriteOther(StringBuilder text, Token token, double value)
    {
        if (token.Kind is TokenKind.General or TokenKind.Text)
            text.Append(NumberFormat.WriteGeneral(value));
        else
            text.Append(token.Text);
    }

    private void WriteFraction(StringBuilder text, double value, int slash)
    {
        // The places of the numerator are those next to the stroke; others before them are of the whole number.
        int last = _tokens.FindLastIndex(slash, token => token.Kind is TokenKind.Digit);
        int first = last;
        while (first > 0 && _tokens[first - 1].Kind is TokenKind.Digit)
            first--;
        int end = slash + 1;
        while (end < _tokens.Count && _tokens[end] is { Kind: TokenKind.Literal, Text: " " })
            end++;
        int lower = end;
        while (end < _tokens.Count && (_tokens[end].Kind is TokenKind.Digit || IsNumber(_tokens[end])))
            end++;
        bool isMixed = _tokens.FindIndex(token => token.Kind is TokenKind.Digit) < first;
        double whole = isMixed ? Math.Floor(value) : 0;
        double rest = value - whole;
        // A denominator with a digit of its own is that number; one of zeros alone is a place for any.
        string fixedLower = string.Concat(_tokens.GetRange(lower, end - lower).Where(IsNumber).Select(token => token.Text));
        bool isFixed =
            int.TryParse(fixedLower, NumberStyles.None, CultureInfo.InvariantCulture, out int denominator) && denominator > 0;
        (long upper, long below) = isFixed
            ? ((long)Math.Min(Math.Round(rest * denominator, MidpointRounding.AwayFromZero), long.MaxValue / 2), denominator)
            : Approximate(rest, (int)Math.Pow(10, Math.Clamp(end - lower, 1, 7)) - 1);
        if (isMixed && upper >= below)
        {
            whole++;
            upper = 0;
        }

        if (isMixed)
            WriteWhole(
                text,
                whole == 0 && upper != 0 ? ""
                    : DecimalDigits.Of(whole) is { IsZero: false } all ? all.Whole
                    : "0",
                0,
                first,
                _groups
            );
        int start = text.Length;
        WriteWhole(text, upper.ToString(CultureInfo.InvariantCulture), first, last + 1, false);
        for (int i = last + 1; i < lower; i++)
            text.Append(_tokens[i].Text);
        if (isFixed)
            text.Append(fixedLower);
        else
        {
            // The digits below the stroke begin at its side.
            string digits = below.ToString(CultureInfo.InvariantCulture);
            text.Append(digits);
            for (int i = digits.Length; i < end - lower; i++)
                WritePlace(text, _tokens[lower + i].Text[0]);
        }

        // Nothing over something is left out, but keeps its place.
        if (isMixed && upper == 0)
        {
            int length = text.Length - start;
            text.Length = start;
            text.Append(' ', length);
        }

        for (int i = end; i < _tokens.Count; i++)
            WriteOther(text, _tokens[i], value);

        static bool IsNumber(Token token) =>
            token is { Kind: TokenKind.Literal, Text: [>= '0' and <= '9'] }
            || (token.Kind is TokenKind.Digit && token.Text == "0");
    }

    // The nearest fraction with a denominator that is not over a limit, by continued fractions.
    private static (long Upper, long Lower) Approximate(double value, int limit)
    {
        long upperBefore = 0,
            lowerBefore = 1,
            upper = 1,
            lower = 0;
        double rest = value;
        while (true)
        {
            double whole = Math.Floor(rest);
            if (whole > long.MaxValue / 4 / Math.Max(Math.Max(lower, upper), 1))
                break;
            long nextLower = (long)whole * lower + lowerBefore;
            if (nextLower > limit)
                break;
            (upperBefore, upper) = (upper, (long)whole * upper + upperBefore);
            (lowerBefore, lower) = (lower, nextLower);
            if (rest - whole < 5e-8)
                break;
            rest = 1 / (rest - whole);
        }

        return (upper, Math.Max(lower, 1));
    }

    internal StringBuilder WriteDate(StringBuilder text, SheetDate date)
    {
        int hour = date.Seconds / 3600,
            minute = date.Seconds / 60 % 60,
            second = date.Seconds % 60;
        DateTimeFormatInfo names = CultureInfo.InvariantCulture.DateTimeFormat;
        foreach ((TokenKind kind, string letters) in _tokens)
        {
            switch (kind)
            {
                case TokenKind.Year:
                    Number(letters.Length == 2 ? date.Year % 100 : date.Year, letters.Length);
                    break;
                case TokenKind.ThaiYear:
                    Number(letters.Length == 2 ? (date.Year + 543) % 100 : date.Year + 543, letters.Length);
                    break;
                case TokenKind.Month when letters.Length <= 2:
                    Number(date.Month, letters.Length);
                    break;
                case TokenKind.Month:
                    string month = names.GetMonthName(date.Month);
                    text.Append(
                        letters.Length switch
                        {
                            3 => month[..3],
                            5 => month[..1],
                            _ => month,
                        }
                    );
                    break;
                case TokenKind.Day when letters.Length <= 2:
                    Number(date.Day, letters.Length);
                    break;
                case TokenKind.Day:
                    string day = names.GetDayName((DayOfWeek)date.WeekDay);
                    text.Append(letters.Length == 3 ? day[..3] : day);
                    break;
                case TokenKind.Hour:
                    Number(_isTwelveHours ? (hour + 11) % 12 + 1 : hour, Math.Min(letters.Length, 2));
                    break;
                case TokenKind.Minute:
                    Number(minute, letters.Length);
                    break;
                case TokenKind.Second:
                    Number(second, Math.Min(letters.Length, 2));
                    break;
                case TokenKind.SecondFraction:
                    string all = date.Fraction.ToString(CultureInfo.InvariantCulture).PadLeft(FractionDigits, '0');
                    text.Append('.').Append(all.AsSpan(0, letters.Length));
                    break;
                case TokenKind.HalfDay:
                    text.Append(letters == "A/P" ? (hour < 12 ? "A" : "P") : (hour < 12 ? "AM" : "PM"));
                    break;
                case TokenKind.AllHours:
                    Number(date.Days * 24 + hour, letters.Length);
                    break;
                case TokenKind.AllMinutes:
                    Number((date.Days * 24 + hour) * 60 + minute, letters.Length);
                    break;
                case TokenKind.AllSeconds:
                    Number(date.Days * 86400 + date.Seconds, letters.Length);
                    break;
                default:
                    text.Append(letters);
                    break;
            }
        }

        return text;

        void Number(long number, int width) => text.Append(number.ToString(CultureInfo.InvariantCulture).PadLeft(width, '0'));
    }

    // The most letters a cell can hold.
    private const int MaxText = 32_767;

    private readonly record struct Token(TokenKind Kind, string Text);

    private enum TokenKind
    {
        Literal,
        Digit,
        Point,
        Comma,
        Percent,
        Slash,
        Exponent,
        General,
        Text,
        Year,
        ThaiYear,
        Month,
        Day,
        Hour,
        Minute,
        Second,
        SecondFraction,
        HalfDay,
        AllHours,
        AllMinutes,
        AllSeconds,
    }
}
