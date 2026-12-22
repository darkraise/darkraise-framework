using System.Globalization;

namespace Darkraise.Css.Values;

/// <summary>What relative lengths resolve against, in CSS pixels.</summary>
internal readonly record struct CssLengthContext(
    double FontSize,
    double RootFontSize,
    double ExHeight,
    double ChWidth,
    double ViewportWidth,
    double ViewportHeight
);

/// <summary>
/// A number, percentage or dimension, or a math function (<c>calc()</c>, <c>min()</c>, <c>max()</c>,
/// <c>clamp()</c>) over them. The parser folds what it can, so a <c>calc()</c> of absolute lengths is a literal; what
/// is left needs a font size, a viewport or a percentage basis. A range a property imposes (non-negative widths) is
/// not applied to a math function here: CSS clamps it when the value is computed.
/// </summary>
internal abstract class CssNumeric : CssValue
{
    // Lengths in CSS pixels stay inside what Chrome's layout units hold, so an infinite calc() lays out finitely.
    private const double LargestLength = 33_554_428;

    private protected CssNumeric(CssNumericKind kind) => Kind = kind;

    internal CssNumericKind Kind { get; }

    /// <summary>What the author wrote for a specified value whose own form says another thing: 12pt, center, calc(3px).</summary>
    internal string? Written { get; private set; }

    internal CssNumeric WithText(string text)
    {
        var copy = (CssNumeric)MemberwiseClone();
        copy.Written = text;
        return copy;
    }

    internal static CssNumericLiteral Zero { get; } = new(0, CssUnit.Px);

    internal static CssNumericLiteral Percent(double value) => new(value, CssUnit.Percent);

    internal static CssNumericLiteral Px(double value) => new(value, CssUnit.Px);

    internal static CssNumericLiteral Number(double value) => new(value, CssUnit.None);

    internal bool IsLiteral(out double value, out CssUnit unit)
    {
        if (this is CssNumericLiteral literal)
        {
            (value, unit) = (literal.Value, literal.Unit);
            return true;
        }
        (value, unit) = (0, CssUnit.None);
        return false;
    }

    /// <summary>Whether the value holds a percentage, so it needs a basis.</summary>
    internal abstract bool HasPercent { get; }

    /// <summary>
    /// The value in px, deg, s, fr or as a number; a percentage resolves against <paramref name="percentBasis"/>
    /// (100 for a value that is only a percentage gives the percentage itself). NaN becomes 0 and an infinite length
    /// the largest one, as CSS Values says for a top-level math function.
    /// </summary>
    internal double Resolve(in CssLengthContext context, double percentBasis)
    {
        double value = Evaluate(context, percentBasis);
        if (double.IsNaN(value))
            return 0;
        if (Kind is CssNumericKind.Length or CssNumericKind.LengthPercentage)
            return Math.Clamp(value, -LargestLength, LargestLength);
        return value;
    }

    private protected abstract double Evaluate(in CssLengthContext context, double percentBasis);

    private protected static double EvaluateOf(CssNumeric node, in CssLengthContext context, double percentBasis) =>
        node.Evaluate(context, percentBasis);
}

internal sealed class CssNumericLiteral(double value, CssUnit unit) : CssNumeric(CssUnits.KindOf(unit))
{
    internal double Value { get; } = value;

    internal CssUnit Unit { get; } = unit;

    internal override bool HasPercent => Unit == CssUnit.Percent;

    private protected override double Evaluate(in CssLengthContext context, double percentBasis) =>
        Unit switch
        {
            CssUnit.Percent => Value * percentBasis / 100,
            CssUnit.Em => Value * context.FontSize,
            CssUnit.Rem => Value * context.RootFontSize,
            CssUnit.Ex => Value * context.ExHeight,
            CssUnit.Ch => Value * context.ChWidth,
            CssUnit.Vw => Value * context.ViewportWidth / 100,
            CssUnit.Vh => Value * context.ViewportHeight / 100,
            CssUnit.Vmin => Value * Math.Min(context.ViewportWidth, context.ViewportHeight) / 100,
            CssUnit.Vmax => Value * Math.Max(context.ViewportWidth, context.ViewportHeight) / 100,
            _ => CssUnits.Canonical(Value, Unit).Value,
        };

    public override string ToString()
    {
        string number = Value.ToString("R", CultureInfo.InvariantCulture);
        return Unit switch
        {
            CssUnit.None => number,
            CssUnit.Percent => number + "%",
            _ => number + Unit.ToString().ToLowerInvariant(),
        };
    }
}

internal sealed class CssNumericSum(IReadOnlyList<CssNumeric> terms, CssNumericKind kind) : CssNumeric(kind)
{
    internal IReadOnlyList<CssNumeric> Terms { get; } = terms;

    internal override bool HasPercent => Terms.Any(t => t.HasPercent);

    private protected override double Evaluate(in CssLengthContext context, double percentBasis)
    {
        double sum = 0;
        foreach (CssNumeric term in Terms)
            sum += EvaluateOf(term, context, percentBasis);
        return sum;
    }

    public override string ToString() => $"({string.Join(" + ", Terms)})";
}

// A term times a number: every number in a math function folds to a constant, so a product of two non-numbers never
// parses and division is a product by the reciprocal.
internal sealed class CssNumericProduct(CssNumeric term, double factor) : CssNumeric(term.Kind)
{
    internal CssNumeric Term { get; } = term;

    internal double Factor { get; } = factor;

    internal override bool HasPercent => Term.HasPercent;

    private protected override double Evaluate(in CssLengthContext context, double percentBasis) =>
        EvaluateOf(Term, context, percentBasis) * Factor;

    public override string ToString() => $"({Term} * {Factor.ToString("R", CultureInfo.InvariantCulture)})";
}

internal sealed class CssNumericMinMax(bool isMax, IReadOnlyList<CssNumeric> arguments, CssNumericKind kind) : CssNumeric(kind)
{
    internal bool IsMax { get; } = isMax;

    internal IReadOnlyList<CssNumeric> Arguments { get; } = arguments;

    internal override bool HasPercent => Arguments.Any(a => a.HasPercent);

    private protected override double Evaluate(in CssLengthContext context, double percentBasis)
    {
        double result = EvaluateOf(Arguments[0], context, percentBasis);
        for (int i = 1; i < Arguments.Count; i++)
        {
            double value = EvaluateOf(Arguments[i], context, percentBasis);
            if (double.IsNaN(value) || double.IsNaN(result))
                result = double.NaN;
            else
                result = IsMax ? Math.Max(result, value) : Math.Min(result, value);
        }
        return result;
    }

    public override string ToString() => $"{(IsMax ? "max" : "min")}({string.Join(", ", Arguments)})";
}

internal sealed class CssNumericClamp(CssNumeric minimum, CssNumeric value, CssNumeric maximum, CssNumericKind kind)
    : CssNumeric(kind)
{
    internal CssNumeric Minimum { get; } = minimum;

    internal CssNumeric Value { get; } = value;

    internal CssNumeric Maximum { get; } = maximum;

    internal override bool HasPercent => Minimum.HasPercent || Value.HasPercent || Maximum.HasPercent;

    // max(MIN, min(VAL, MAX)): the minimum wins over a smaller maximum.
    private protected override double Evaluate(in CssLengthContext context, double percentBasis)
    {
        double minimum = EvaluateOf(Minimum, context, percentBasis);
        double value = EvaluateOf(Value, context, percentBasis);
        double maximum = EvaluateOf(Maximum, context, percentBasis);
        if (double.IsNaN(minimum) || double.IsNaN(value) || double.IsNaN(maximum))
            return double.NaN;
        return Math.Max(minimum, Math.Min(value, maximum));
    }

    public override string ToString() => $"clamp({Minimum}, {Value}, {Maximum})";
}
