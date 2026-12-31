using System.Globalization;

namespace Darkraise.Css.Values;

internal enum CssMathFunction : byte
{
    // round() by its strategy.
    Nearest,
    Up,
    Down,
    ToZero,
    Mod,
    Rem,
    Abs,
    Sign,
    Sin,
    Cos,
    Tan,
    Asin,
    Acos,
    Atan,
    Atan2,
    Pow,
    Sqrt,
    Hypot,
    Log,
    Exp,

    // A product with a number, and a quotient, whose number is only known with the element's lengths.
    Product,
    Quotient,
}

/// <summary>
/// The other math functions of CSS Values 4 §10. An angle in is in degrees, or in radians for a number, and one out in degrees.
/// </summary>
internal sealed class CssNumericFunction(CssMathFunction function, IReadOnlyList<CssNumeric> arguments, CssNumericKind kind)
    : CssNumeric(kind, arguments.Any(a => a.HasPercent), 1 + arguments.Sum(a => a.Size))
{
    internal CssMathFunction Function { get; } = function;

    internal IReadOnlyList<CssNumeric> Arguments { get; } = arguments;

    // What it is without anything to resolve against.
    internal double Value() => Evaluate(default, 0);

    private protected override double Evaluate(in CssLengthContext context, double percentBasis)
    {
        if (Function == CssMathFunction.Hypot && Arguments.Count > 2)
        {
            double sum = 0;
            foreach (CssNumeric argument in Arguments)
                sum = Hypotenuse(sum, EvaluateOf(argument, context, percentBasis));
            return sum;
        }
        double first = EvaluateOf(Arguments[0], context, percentBasis);
        double second = Arguments.Count > 1 ? EvaluateOf(Arguments[1], context, percentBasis) : double.NaN;
        return Function switch
        {
            CssMathFunction.Mod => Modulus(first, second),
            CssMathFunction.Rem => first % second,
            CssMathFunction.Abs => Math.Abs(first),
            CssMathFunction.Sign => first > 0 ? 1
            : first < 0 ? -1
            : first,
            CssMathFunction.Sin or CssMathFunction.Cos or CssMathFunction.Tan => Circular(
                Arguments[0].Kind == CssNumericKind.Angle ? first : double.RadiansToDegrees(first)
            ),
            CssMathFunction.Asin => double.RadiansToDegrees(Math.Asin(first)),
            CssMathFunction.Acos => double.RadiansToDegrees(Math.Acos(first)),
            CssMathFunction.Atan => double.RadiansToDegrees(Math.Atan(first)),
            CssMathFunction.Atan2 => double.RadiansToDegrees(Math.Atan2(first, second)),
            CssMathFunction.Pow => Math.Pow(first, second),
            CssMathFunction.Sqrt => Math.Sqrt(first),
            CssMathFunction.Hypot => Arguments.Count == 1 ? Math.Abs(first) : Hypotenuse(first, second),
            CssMathFunction.Log => Arguments.Count == 1 ? Math.Log(first) : Math.Log(first) / Math.Log(second),
            CssMathFunction.Exp => Math.Exp(first),
            CssMathFunction.Product => first * second,
            CssMathFunction.Quotient => first / second,
            _ => Round(first, second),
        };
    }

    private static double Hypotenuse(double a, double b)
    {
        double largest = Math.Max(Math.Abs(a), Math.Abs(b));
        return largest == 0 || double.IsInfinity(largest) || double.IsNaN(largest)
            ? largest
            : largest * Math.Sqrt((a / largest * (a / largest)) + (b / largest * (b / largest)));
    }

    // The value takes the sign of the step.
    private static double Modulus(double value, double step)
    {
        if (double.IsInfinity(step) && double.IsFinite(value))
            return value == 0 || double.IsNegative(value) == double.IsNegative(step) ? value : double.NaN;
        double rest = value % step;
        return rest != 0 && double.IsNegative(rest) != double.IsNegative(step) ? rest + step : rest;
    }

    // Quarter turns are exact, so that the cosine of 90 degrees is 0 and its tangent infinite.
    private double Circular(double degrees)
    {
        double turned = degrees % 360;
        if (turned % 90 == 0)
        {
            int quarter = ((int)(turned / 90) + 4) % 4;
            return Function switch
            {
                CssMathFunction.Sin => quarter is 1 ? 1
                : quarter is 3 ? -1
                : 0,
                CssMathFunction.Cos => quarter is 0 ? 1
                : quarter is 2 ? -1
                : 0,
                _ => quarter is 1 ? double.PositiveInfinity
                : quarter is 3 ? double.NegativeInfinity
                : 0,
            };
        }
        double radians = double.DegreesToRadians(turned);
        return Function switch
        {
            CssMathFunction.Sin => Math.Sin(radians),
            CssMathFunction.Cos => Math.Cos(radians),
            _ => Math.Tan(radians),
        };
    }

    private double Round(double value, double step)
    {
        step = Math.Abs(step);
        if (step == 0 || double.IsNaN(step) || double.IsNaN(value) || double.IsInfinity(step) && double.IsInfinity(value))
            return double.NaN;
        if (double.IsInfinity(value))
            return value;
        if (double.IsInfinity(step))
            return Function switch
            {
                CssMathFunction.Up when value > 0 => double.PositiveInfinity,
                CssMathFunction.Down when value < 0 => double.NegativeInfinity,
                _ => 0,
            };
        double steps = value / step;
        return step
            * Function switch
            {
                CssMathFunction.Up => Math.Ceiling(steps),
                CssMathFunction.Down => Math.Floor(steps),
                CssMathFunction.ToZero => Math.Truncate(steps),
                _ => Math.Floor(steps + 0.5),
            };
    }

    // The name a function is written with, and the words in front of its arguments.
    internal string Opening =>
        Function switch
        {
            CssMathFunction.Nearest => "round(",
            CssMathFunction.Up => "round(up, ",
            CssMathFunction.Down => "round(down, ",
            CssMathFunction.ToZero => "round(to-zero, ",
            CssMathFunction.Product or CssMathFunction.Quotient => "(",
            _ => Function.ToString().ToLowerInvariant() + "(",
        };

    internal string Separator =>
        Function switch
        {
            CssMathFunction.Product => " * ",
            CssMathFunction.Quotient => " / ",
            _ => ", ",
        };

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Opening}{string.Join(Separator, Arguments)})");
}
