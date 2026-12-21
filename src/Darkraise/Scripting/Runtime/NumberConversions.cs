using System.Globalization;
using System.Numerics;
using System.Text;

namespace Darkraise.Scripting.Runtime;

/// <summary>
/// Number.prototype's text forms (toFixed, toExponential, toPrecision, a radix's toString, en-US toLocaleString) and
/// the global parseInt and parseFloat. Rounding works on the double's exact value, a tie going to the larger digits,
/// as the standard has it; .NET's own formats round a tie to even.
/// </summary>
internal static class NumberConversions
{
    private const string RadixDigits = "0123456789abcdefghijklmnopqrstuvwxyz";

    public static string ToFixed(double x, int fractionDigits)
    {
        if (double.IsNaN(x))
            return "NaN";
        if (Math.Abs(x) >= 1e21)
            return NumberFormatter.ToString(x);
        string sign = x < 0 ? "-" : "";
        string m = Rounded(Math.Abs(x), fractionDigits).ToString(CultureInfo.InvariantCulture);
        if (fractionDigits == 0)
            return sign + m;
        if (m.Length <= fractionDigits)
            m = new string('0', fractionDigits + 1 - m.Length) + m;
        return $"{sign}{m.AsSpan(0, m.Length - fractionDigits)}.{m.AsSpan(m.Length - fractionDigits)}";
    }

    // fractionDigits null: as many digits as the value needs.
    public static string ToExponential(double x, int? fractionDigits)
    {
        string sign = x < 0 ? "-" : "";
        x = Math.Abs(x);
        string digits;
        int e;
        if (x == 0)
        {
            digits = new string('0', (fractionDigits ?? 0) + 1);
            e = 0;
        }
        else if (fractionDigits is { } f)
            (digits, e) = SignificantDigits(x, f + 1);
        else
        {
            (digits, int n) = NumberFormatter.ShortestDigits(x);
            e = n - 1;
        }
        var text = new StringBuilder(sign).Append(digits[0]);
        if (digits.Length > 1)
            text.Append('.').Append(digits, 1, digits.Length - 1);
        return text.Append(e < 0 ? "e-" : "e+").Append(Math.Abs(e)).ToString();
    }

    public static string ToPrecision(double x, int precision)
    {
        string sign = x < 0 ? "-" : "";
        x = Math.Abs(x);
        string digits;
        int e;
        if (x == 0)
        {
            digits = new string('0', precision);
            e = 0;
        }
        else
            (digits, e) = SignificantDigits(x, precision);
        if (e < -6 || e >= precision)
        {
            var text = new StringBuilder(sign).Append(digits[0]);
            if (precision > 1)
                text.Append('.').Append(digits, 1, digits.Length - 1);
            return text.Append(e < 0 ? "e-" : "e+").Append(Math.Abs(e)).ToString();
        }
        if (e == precision - 1)
            return sign + digits;
        if (e >= 0)
            return $"{sign}{digits.AsSpan(0, e + 1)}.{digits.AsSpan(e + 1)}";
        return $"{sign}0.{new string('0', -(e + 1))}{digits}";
    }

    // The `count` digits n and the exponent e with n × 10^(e - count + 1) nearest the value.
    private static (string Digits, int Exponent) SignificantDigits(double x, int count)
    {
        int e = (int)Math.Floor(Math.Log10(x));
        BigInteger low = BigInteger.Pow(10, count - 1);
        BigInteger high = low * 10;
        while (true)
        {
            BigInteger n = Rounded(x, count - 1 - e);
            if (n >= high)
                e++;
            else if (n < low)
                e--;
            else
                return (n.ToString(CultureInfo.InvariantCulture), e);
        }
    }

    // The integer nearest x × 10^scale, a tie rounded up.
    private static BigInteger Rounded(double x, int scale)
    {
        long bits = BitConverter.DoubleToInt64Bits(x);
        int biased = (int)((bits >> 52) & 0x7FF);
        long fraction = bits & 0xFFFFFFFFFFFFFL;
        BigInteger numerator = biased == 0 ? fraction : fraction | (1L << 52);
        int exponent = biased == 0 ? -1074 : biased - 1075;
        BigInteger denominator = BigInteger.One;
        if (exponent >= 0)
            numerator <<= exponent;
        else
            denominator <<= -exponent;
        if (scale >= 0)
            numerator *= BigInteger.Pow(10, scale);
        else
            denominator *= BigInteger.Pow(10, -scale);
        BigInteger quotient = BigInteger.DivRem(numerator, denominator, out BigInteger remainder);
        return remainder * 2 >= denominator ? quotient + 1 : quotient;
    }

    // V8's DoubleToRadixCString: fraction digits only as far as the double's precision reaches, rounded to even.
    public static string ToRadixString(double value, int radix)
    {
        if (double.IsNaN(value))
            return "NaN";
        if (double.IsInfinity(value))
            return value > 0 ? "Infinity" : "-Infinity";
        if (value == 0)
            return "0";
        bool negative = value < 0;
        if (negative)
            value = -value;
        double integer = Math.Floor(value);
        double fraction = value - integer;
        double delta = 0.5 * (Math.BitIncrement(value) - value);
        delta = Math.Max(double.Epsilon, delta);
        var fractionText = new StringBuilder();
        if (fraction >= delta)
        {
            do
            {
                fraction *= radix;
                delta *= radix;
                int digit = (int)fraction;
                fractionText.Append(RadixDigits[digit]);
                fraction -= digit;
                if ((fraction > 0.5 || (fraction == 0.5 && (digit & 1) != 0)) && fraction + delta > 1)
                {
                    // Carries back through the digits written, and into the integer part past the first.
                    while (true)
                    {
                        if (fractionText.Length == 0)
                        {
                            integer += 1;
                            break;
                        }
                        char last = fractionText[^1];
                        fractionText.Length--;
                        int lastDigit = last > '9' ? last - 'a' + 10 : last - '0';
                        if (lastDigit + 1 < radix)
                        {
                            fractionText.Append(RadixDigits[lastDigit + 1]);
                            break;
                        }
                    }
                    break;
                }
            } while (fraction >= delta);
        }
        var integerText = new StringBuilder();
        // Digits below the double's precision are zeros.
        while (BinaryExponent(integer / radix) > 0)
        {
            integer /= radix;
            integerText.Append('0');
        }
        do
        {
            double remainder = integer % radix;
            integerText.Append(RadixDigits[(int)remainder]);
            integer = (integer - remainder) / radix;
        } while (integer > 0);
        if (negative)
            integerText.Append('-');
        var text = new StringBuilder(integerText.Length + fractionText.Length + 1);
        for (int i = integerText.Length - 1; i >= 0; i--)
            text.Append(integerText[i]);
        if (fractionText.Length > 0)
            text.Append('.').Append(fractionText);
        return text.ToString();
    }

    // The exponent of the double as a 53-bit integer times a power of two.
    private static int BinaryExponent(double value)
    {
        long bits = BitConverter.DoubleToInt64Bits(value);
        int biased = (int)((bits >> 52) & 0x7FF);
        return biased == 0 ? -1074 : biased - 1075;
    }

    // en-US with Intl's defaults: grouped thousands, at most three fraction digits rounded half up from the shortest
    // digits of the value.
    public static string ToLocaleString(double x)
    {
        if (double.IsNaN(x))
            return "NaN";
        if (double.IsInfinity(x))
            return x > 0 ? "∞" : "-∞";
        string sign = double.IsNegative(x) ? "-" : "";
        BigInteger thousandths = BigInteger.Zero;
        if (x != 0)
        {
            (string digits, int n) = NumberFormatter.ShortestDigits(Math.Abs(x));
            BigInteger value = BigInteger.Parse(digits, CultureInfo.InvariantCulture);
            int scale = n - digits.Length + 3;
            if (scale >= 0)
                thousandths = value * BigInteger.Pow(10, scale);
            else
            {
                BigInteger divisor = BigInteger.Pow(10, -scale);
                thousandths = BigInteger.DivRem(value, divisor, out BigInteger remainder);
                if (remainder * 2 >= divisor)
                    thousandths += 1;
            }
        }
        BigInteger whole = BigInteger.DivRem(thousandths, 1000, out BigInteger part);
        string integer = whole.ToString(CultureInfo.InvariantCulture);
        var text = new StringBuilder(sign);
        for (int i = 0; i < integer.Length; i++)
        {
            if (i > 0 && (integer.Length - i) % 3 == 0)
                text.Append(',');
            text.Append(integer[i]);
        }
        if (!part.IsZero)
            text.Append('.').Append(((int)part).ToString("000", CultureInfo.InvariantCulture).TrimEnd('0'));
        return text.ToString();
    }

    // parseInt over a string already converted; radix is ToInt32 of the argument.
    public static double ParseInt(string text, int radix)
    {
        ReadOnlySpan<char> s = text.AsSpan();
        int start = 0;
        while (start < s.Length && NumberFormatter.IsWhiteSpace(s[start]))
            start++;
        s = s[start..];
        double sign = 1;
        if (s.Length > 0 && s[0] is '+' or '-')
        {
            sign = s[0] == '-' ? -1 : 1;
            s = s[1..];
        }
        bool stripPrefix = true;
        if (radix != 0)
        {
            if (radix is < 2 or > 36)
                return double.NaN;
            if (radix != 16)
                stripPrefix = false;
        }
        else
            radix = 10;
        if (stripPrefix && s.Length >= 2 && s[0] == '0' && s[1] is 'x' or 'X')
        {
            s = s[2..];
            radix = 16;
        }
        int end = 0;
        while (end < s.Length && DigitValue(s[end]) < radix)
            end++;
        if (end == 0)
            return double.NaN;
        ReadOnlySpan<char> digits = s[..end];
        double value;
        if (radix == 10)
            value = double.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);
        else
        {
            value = 0;
            foreach (char c in digits)
                value = value * radix + DigitValue(c);
        }
        return sign * value;
    }

    private static int DigitValue(char c) =>
        c switch
        {
            >= '0' and <= '9' => c - '0',
            >= 'a' and <= 'z' => c - 'a' + 10,
            >= 'A' and <= 'Z' => c - 'A' + 10,
            _ => 99,
        };

    // parseFloat: the longest prefix that is a StrDecimalLiteral, after leading white space.
    public static double ParseFloat(string text)
    {
        ReadOnlySpan<char> s = text.AsSpan();
        int i = 0;
        while (i < s.Length && NumberFormatter.IsWhiteSpace(s[i]))
            i++;
        s = s[i..];
        i = 0;
        bool negative = false;
        if (i < s.Length && s[i] is '+' or '-')
        {
            negative = s[i] == '-';
            i++;
        }
        if (s[i..].StartsWith("Infinity", StringComparison.Ordinal))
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
            int point = i++;
            int fraction = 0;
            while (i < s.Length && char.IsAsciiDigit(s[i]))
            {
                i++;
                fraction++;
            }
            if (fraction == 0)
                i = point;
            digits += fraction;
        }
        if (digits == 0)
            return double.NaN;
        if (i < s.Length && s[i] is 'e' or 'E')
        {
            int mark = i++;
            if (i < s.Length && s[i] is '+' or '-')
                i++;
            int exponent = 0;
            while (i < s.Length && char.IsAsciiDigit(s[i]))
            {
                i++;
                exponent++;
            }
            if (exponent == 0)
                i = mark;
        }
        double value = double.Parse(
            s[start..i],
            NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture
        );
        return negative ? -value : value;
    }
}
