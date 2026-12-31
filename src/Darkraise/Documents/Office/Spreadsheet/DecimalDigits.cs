using System.Globalization;

namespace Darkraise.Documents.Office.Spreadsheet;

/// <summary>
/// A number of at least zero as its decimal digits. Excel keeps fifteen of them, and rounds those rather than the binary number:
/// 1.005 becomes 1.01.
/// </summary>
/// <param name="digits">The digits without zeros at either end.</param>
/// <param name="point">Where the point is: the number of digits before it, or below zero the zeros after it.</param>
internal readonly struct DecimalDigits(string digits, int point)
{
    private readonly string _digits = digits;

    internal int Count => _digits.Length;

    internal bool IsZero => _digits.Length == 0;

    /// <summary>The power of ten of the first digit.</summary>
    internal int Exponent => IsZero ? 0 : point - 1;

    /// <summary>The digits before the point; empty below one.</summary>
    internal string Whole =>
        point <= 0 ? ""
        : _digits.Length >= point ? _digits[..point]
        : _digits.PadRight(point, '0');

    /// <summary>The digits after the point, without zeros at the end.</summary>
    internal string Fraction =>
        IsZero || point >= _digits.Length ? ""
        : point >= 0 ? _digits[point..]
        : new string('0', -point) + _digits;

    internal static DecimalDigits Of(double value)
    {
        if (value == 0)
            return new DecimalDigits("", 0);
        // d.dddddddddddddde+xxx
        string text = value.ToString("E14", CultureInfo.InvariantCulture);
        return Trim(
            text[0] + text[2..16],
            int.Parse(text.AsSpan(17), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture) + 1
        );
    }

    private static DecimalDigits Trim(string digits, int point)
    {
        string end = digits.TrimEnd('0');
        string all = end.TrimStart('0');
        return all.Length == 0 ? new DecimalDigits("", 0) : new DecimalDigits(all, point - (end.Length - all.Length));
    }

    /// <summary>The number times a power of ten.</summary>
    internal DecimalDigits Shift(int power) => IsZero ? this : new DecimalDigits(_digits, point + power);

    /// <summary>The number with at most some digits after the point; a five goes up.</summary>
    internal DecimalDigits Round(int places)
    {
        int kept = point + places;
        if (kept >= _digits.Length)
            return this;
        if (kept < 0)
            return new DecimalDigits("", 0);
        if (_digits[kept] < '5')
            return Trim(_digits[..kept], point);
        char[] up = ("0" + _digits[..kept]).ToCharArray();
        int at = up.Length - 1;
        while (up[at] == '9')
            up[at--] = '0';
        up[at]++;
        return Trim(new string(up), point + 1);
    }

    internal double ToDouble() =>
        IsZero ? 0 : double.Parse($"{_digits}E{point - _digits.Length}", NumberStyles.Float, CultureInfo.InvariantCulture);

    public override string ToString() => $"{(Whole.Length == 0 ? "0" : Whole)}{(Fraction.Length == 0 ? "" : ".")}{Fraction}";
}
