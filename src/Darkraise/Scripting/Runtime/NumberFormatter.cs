using System.Globalization;
using System.Text;

namespace Darkraise.Scripting.Runtime;

/// <summary>ECMAScript's Number::toString and StringToNumber, in radix 10.</summary>
internal static class NumberFormatter
{
    private static readonly string[] SmallIntegers =
    [
        .. Enumerable.Range(0, 256).Select(i => i.ToString(CultureInfo.InvariantCulture)),
    ];

    public static string ToString(uint value) =>
        value < SmallIntegers.Length ? SmallIntegers[value] : value.ToString(CultureInfo.InvariantCulture);

    public static string ToString(double value)
    {
        if (double.IsNaN(value))
            return "NaN";
        if (value == 0)
            return "0";
        if (double.IsInfinity(value))
            return value > 0 ? "Infinity" : "-Infinity";
        if (value is > 0 and < 256 && value == Math.Floor(value))
            return SmallIntegers[(int)value];
        if (value is > -2147483648.0 and < 2147483648.0 && value == Math.Floor(value))
            return ((int)value).ToString(CultureInfo.InvariantCulture);

        // The shortest digits that round-trip, then the spec's layout of them.
        (string digits, int n) = ShortestDigits(Math.Abs(value));
        var builder = new StringBuilder(32);
        if (value < 0)
            builder.Append('-');
        int k = digits.Length;
        if (k <= n && n <= 21)
        {
            builder.Append(digits).Append('0', n - k);
        }
        else if (0 < n && n <= 21)
        {
            builder.Append(digits, 0, n).Append('.').Append(digits, n, k - n);
        }
        else if (-6 < n && n <= 0)
        {
            builder.Append("0.").Append('0', -n).Append(digits);
        }
        else
        {
            int e = n - 1;
            builder.Append(digits[0]);
            if (k > 1)
                builder.Append('.').Append(digits, 1, k - 1);
            builder.Append('e').Append(e >= 0 ? '+' : '-').Append(Math.Abs(e).ToString(CultureInfo.InvariantCulture));
        }
        return builder.ToString();
    }

    // The shortest digits that give back a positive finite value, and the position n of the decimal point: the value is
    // 0.d1d2...dk × 10^n.
    public static (string Digits, int N) ShortestDigits(double value) =>
        Decompose(value.ToString("R", CultureInfo.InvariantCulture));

    // .NET's round-trip text ("123.45", "1.2345E-07", "1E+21") as significant digits and the position n of the decimal
    // point: the value is 0.d1d2...dk × 10^n.
    private static (string Digits, int N) Decompose(string text)
    {
        int exponent = 0;
        int e = text.IndexOfAny(['E', 'e']);
        string mantissa = text;
        if (e >= 0)
        {
            exponent = int.Parse(text.AsSpan(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            mantissa = text[..e];
        }
        int point = mantissa.IndexOf('.');
        string digits = point < 0 ? mantissa : mantissa.Remove(point, 1);
        int integerDigits = point < 0 ? mantissa.Length : point;
        int leading = 0;
        while (leading < digits.Length - 1 && digits[leading] == '0')
            leading++;
        digits = digits[leading..].TrimEnd('0');
        if (digits.Length == 0)
            digits = "0";
        return (digits, integerDigits - leading + exponent);
    }

    // StringToNumber: whitespace around a decimal, hex, octal or binary literal, Infinity, or nothing (0); anything
    // else is NaN.
    public static double Parse(string text)
    {
        ReadOnlySpan<char> s = Trim(text.AsSpan());
        if (s.Length == 0)
            return 0;
        if (s.Length > 2 && s[0] == '0')
        {
            int radix = s[1] switch
            {
                'x' or 'X' => 16,
                'o' or 'O' => 8,
                'b' or 'B' => 2,
                _ => 0,
            };
            if (radix != 0)
                return ParseRadix(s[2..], radix);
        }
        int i = 0;
        bool negative = false;
        if (s[0] is '+' or '-')
        {
            negative = s[0] == '-';
            i = 1;
        }
        if (s[i..].SequenceEqual("Infinity"))
            return negative ? double.NegativeInfinity : double.PositiveInfinity;
        int start = i;
        int digits = 0;
        while (i < s.Length && char.IsAsciiDigit(s[i]))
        {
            i++;
            digits++;
        }
        if (i < s.Length && s[i] == '.')
        {
            i++;
            while (i < s.Length && char.IsAsciiDigit(s[i]))
            {
                i++;
                digits++;
            }
        }
        if (digits == 0)
            return double.NaN;
        if (i < s.Length && s[i] is 'e' or 'E')
        {
            int mark = i++;
            if (i < s.Length && s[i] is '+' or '-')
                i++;
            int exponentDigits = 0;
            while (i < s.Length && char.IsAsciiDigit(s[i]))
            {
                i++;
                exponentDigits++;
            }
            if (exponentDigits == 0)
                i = mark;
        }
        if (i != s.Length)
            return double.NaN;
        double value = double.Parse(
            s[start..],
            NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture
        );
        return negative ? -value : value;
    }

    private static double ParseRadix(ReadOnlySpan<char> s, int radix)
    {
        double value = 0;
        foreach (char c in s)
        {
            int digit = c switch
            {
                >= '0' and <= '9' => c - '0',
                >= 'a' and <= 'z' => c - 'a' + 10,
                >= 'A' and <= 'Z' => c - 'A' + 10,
                _ => 99,
            };
            if (digit >= radix)
                return double.NaN;
            value = value * radix + digit;
        }
        return value;
    }

    public static ReadOnlySpan<char> Trim(ReadOnlySpan<char> s)
    {
        int start = 0;
        int end = s.Length;
        while (start < end && IsWhiteSpace(s[start]))
            start++;
        while (end > start && IsWhiteSpace(s[end - 1]))
            end--;
        return s[start..end];
    }

    // WhiteSpace and LineTerminator of the grammar.
    public static bool IsWhiteSpace(char c) =>
        c
            is '\t'
                or '\n'
                or '\v'
                or '\f'
                or '\r'
                or ' '
                or '\u00A0'
                or '\u1680'
                or '\u2028'
                or '\u2029'
                or '\u202F'
                or '\u205F'
                or '\u3000'
                or '\uFEFF'
        || c is >= '\u2000' and <= '\u200A';
}
