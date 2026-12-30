using System.Globalization;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout;

/// <summary>What a <c>progress</c> or a <c>meter</c> element shows, read from its attributes as HTML §4.10.13-14 says.</summary>
/// <param name="Value">The value, held between the minimum and the maximum.</param>
/// <param name="Minimum">The least value.</param>
/// <param name="Maximum">The greatest value.</param>
/// <param name="Low">Where a meter's low range ends.</param>
/// <param name="High">Where a meter's high range starts.</param>
/// <param name="Optimum">A meter's best value.</param>
internal readonly record struct Gauge(double Value, double Minimum, double Maximum, double Low, double High, double Optimum)
{
    internal float Fraction => Maximum > Minimum ? (float)((Value - Minimum) / (Maximum - Minimum)) : 0;

    // How far the value is from the range that holds the optimum.
    internal GaugeLevel Level
    {
        get
        {
            if (Optimum < Low)
                return Value <= Low ? GaugeLevel.Optimum
                    : Value <= High ? GaugeLevel.Suboptimum
                    : GaugeLevel.Poor;
            if (Optimum > High)
                return Value >= High ? GaugeLevel.Optimum
                    : Value >= Low ? GaugeLevel.Suboptimum
                    : GaugeLevel.Poor;
            return Value >= Low && Value <= High ? GaugeLevel.Optimum : GaugeLevel.Suboptimum;
        }
    }

    internal static Gauge Progress(HtmlElement element)
    {
        double maximum = Number(element, "max") is { } max and > 0 ? max : 1;
        double value = Math.Clamp(Number(element, "value") ?? 0, 0, maximum);
        return new Gauge(value, 0, maximum, 0, maximum, maximum);
    }

    internal static Gauge Meter(HtmlElement element)
    {
        double minimum = Number(element, "min") ?? 0;
        double maximum = Math.Max(minimum, Number(element, "max") ?? 1);
        double low = Math.Clamp(Number(element, "low") ?? minimum, minimum, maximum);
        double high = Math.Clamp(Number(element, "high") ?? maximum, low, maximum);
        return new Gauge(
            Math.Clamp(Number(element, "value") ?? 0, minimum, maximum),
            minimum,
            maximum,
            low,
            high,
            Math.Clamp(Number(element, "optimum") ?? minimum + (maximum - minimum) / 2, minimum, maximum)
        );
    }

    // HTML's rules for parsing floating-point numbers: the number the text starts with, whatever follows it.
    internal static double? Number(HtmlElement element, string attribute)
    {
        ReadOnlySpan<char> text = element.GetAttributeValue(attribute).AsSpan().TrimStart(" \t\n\f\r");
        int end = text is ['+' or '-', ..] ? 1 : 0;
        int digits = Digits(text, ref end);
        if (end < text.Length && text[end] == '.')
        {
            int fraction = end + 1;
            int decimals = Digits(text, ref fraction);
            if (decimals > 0)
                end = fraction;
            digits += decimals;
        }
        if (digits == 0)
            return null;
        if (end < text.Length && text[end] is 'e' or 'E')
        {
            int exponent = end + 1;
            if (exponent < text.Length && text[exponent] is '+' or '-')
                exponent++;
            if (Digits(text, ref exponent) > 0)
                end = exponent;
        }
        return
            double.TryParse(text[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            && double.IsFinite(value)
            ? value
            : null;
    }

    private static int Digits(ReadOnlySpan<char> text, ref int at)
    {
        int start = at;
        while (at < text.Length && char.IsAsciiDigit(text[at]))
            at++;
        return at - start;
    }
}
