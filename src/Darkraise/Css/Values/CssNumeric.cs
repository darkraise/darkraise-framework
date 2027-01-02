using System.Globalization;
using Darkraise.Css.Cascade;
using Darkraise.Css.Selectors;

namespace Darkraise.Css.Values;

/// <summary>What relative lengths resolve against, in CSS pixels.</summary>
internal readonly record struct CssLengthContext(
    double FontSize,
    double RootFontSize,
    double ExHeight,
    double ChWidth,
    double ViewportWidth,
    double ViewportHeight
)
{
    // Counts the terms of the long values resolved against this; null counts nothing.
    internal ISelectorMeter? Meter { get; init; }

    // The element's font, which ex and ch are parts of; null while none is known, for the heights given above.
    internal ElementFont? Font { get; init; }

    // The device pixels a CSS pixel is wide, which lines are painted in whole ones of.
    internal double DevicePixelRatio { get; init; } = 1;

    // The used line height of the element and the root's, which lh and rlh are.
    internal double LineHeight { get; init; }

    internal double RootLineHeight { get; init; }

    // The part of them that is the page's zoom.
    internal double Zoom { get; init; } = 1;

    // The containers around the element; null for one in none, whose container units are those of the viewport.
    internal ContainerUnits? Containers { get; init; }

    // Whether the element's lines run down the page, which is then the axis of cqi.
    internal bool IsVertical { get; init; }

    internal double ContainerWidth => Containers?.Width ?? ViewportWidth;

    internal double ContainerHeight => Containers?.Height ?? ViewportHeight;
}

/// <summary>
/// A number, percentage or dimension, or a math function (<c>calc()</c>, <c>min()</c>, <c>round()</c>, …) over them. The parser folds what it can, so a <c>calc()</c> of absolute lengths is a literal; what
/// is left needs a font size, a viewport or a percentage basis. A range a property imposes (non-negative widths) is
/// not applied to a math function here: CSS clamps it when the value is computed.
/// </summary>
internal abstract class CssNumeric : CssValue
{
    // Lengths in CSS pixels stay inside what Chrome's layout units hold, so an infinite calc() lays out finitely.
    internal const double LargestLength = 33_554_428;

    // From this many terms on a value counts them when it is resolved, and keeps the last result: most of the boxes that
    // share a style resolve it alike.
    private const int LongFrom = 16;

    private Resolved? _last;

    private protected CssNumeric(CssNumericKind kind, bool hasPercent, int size)
    {
        Kind = kind;
        HasPercent = hasPercent;
        Size = size;
    }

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
    internal bool HasPercent { get; }

    /// <summary>How many numbers and functions the value holds, itself included.</summary>
    internal int Size { get; }

    /// <summary>
    /// The value in px, deg, s, fr or as a number; a percentage resolves against <paramref name="percentBasis"/>
    /// (100 for a value that is only a percentage gives the percentage itself). NaN becomes 0 and an infinite length
    /// the largest one, as CSS Values says for a top-level math function.
    /// </summary>
    internal double Resolve(in CssLengthContext context, double percentBasis)
    {
        double value = Size < LongFrom ? Evaluate(context, percentBasis) : EvaluateLong(context, percentBasis);
        if (double.IsNaN(value))
            return 0;
        if (Kind is CssNumericKind.Length or CssNumericKind.LengthPercentage)
            return Math.Clamp(value, -LargestLength, LargestLength);
        return value;
    }

    private double EvaluateLong(in CssLengthContext context, double percentBasis)
    {
        double basis = HasPercent ? percentBasis : 0;
        if (_last is { } last && last.Basis.Equals(basis) && last.Context == context)
            return last.Value;
        context.Meter?.Step(Size);
        double value = Evaluate(context, percentBasis);
        _last = new Resolved(context, basis, value);
        return value;
    }

    private sealed record Resolved(CssLengthContext Context, double Basis, double Value);

    private protected abstract double Evaluate(in CssLengthContext context, double percentBasis);

    private protected static double EvaluateOf(CssNumeric node, in CssLengthContext context, double percentBasis) =>
        node.Evaluate(context, percentBasis);
}

internal sealed class CssNumericLiteral(double value, CssUnit unit)
    : CssNumeric(CssUnits.KindOf(unit), unit == CssUnit.Percent, 1)
{
    internal double Value { get; } = value;

    internal CssUnit Unit { get; } = unit;

    private protected override double Evaluate(in CssLengthContext context, double percentBasis) =>
        Unit switch
        {
            CssUnit.Percent => Value * percentBasis / 100,
            CssUnit.Em => Value * context.FontSize,
            CssUnit.Rem => Value * context.RootFontSize,
            CssUnit.Ex => Value * (context.Font?.ExHeight ?? context.ExHeight),
            CssUnit.Ch => Value * (context.Font?.ChWidth ?? context.ChWidth),
            CssUnit.Lh => Value * context.LineHeight,
            CssUnit.Rlh => Value * context.RootLineHeight,
            CssUnit.Vw => Value * context.ViewportWidth / 100,
            CssUnit.Vh => Value * context.ViewportHeight / 100,
            CssUnit.Vmin => Value * Math.Min(context.ViewportWidth, context.ViewportHeight) / 100,
            CssUnit.Vmax => Value * Math.Max(context.ViewportWidth, context.ViewportHeight) / 100,
            CssUnit.Cqw => Value * context.ContainerWidth / 100,
            CssUnit.Cqh => Value * context.ContainerHeight / 100,
            CssUnit.Cqi => Value * (context.IsVertical ? context.ContainerHeight : context.ContainerWidth) / 100,
            CssUnit.Cqb => Value * (context.IsVertical ? context.ContainerWidth : context.ContainerHeight) / 100,
            CssUnit.Cqmin => Value * Math.Min(context.ContainerWidth, context.ContainerHeight) / 100,
            CssUnit.Cqmax => Value * Math.Max(context.ContainerWidth, context.ContainerHeight) / 100,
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

internal sealed class CssNumericSum(IReadOnlyList<CssNumeric> terms, CssNumericKind kind)
    : CssNumeric(kind, terms.Any(t => t.HasPercent), 1 + terms.Sum(t => t.Size))
{
    internal IReadOnlyList<CssNumeric> Terms { get; } = terms;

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
internal sealed class CssNumericProduct(CssNumeric term, double factor) : CssNumeric(term.Kind, term.HasPercent, 1 + term.Size)
{
    internal CssNumeric Term { get; } = term;

    internal double Factor { get; } = factor;

    private protected override double Evaluate(in CssLengthContext context, double percentBasis) =>
        EvaluateOf(Term, context, percentBasis) * Factor;

    public override string ToString() => $"({Term} * {Factor.ToString("R", CultureInfo.InvariantCulture)})";
}

internal sealed class CssNumericMinMax(bool isMax, IReadOnlyList<CssNumeric> arguments, CssNumericKind kind)
    : CssNumeric(kind, arguments.Any(a => a.HasPercent), 1 + arguments.Sum(a => a.Size))
{
    internal bool IsMax { get; } = isMax;

    internal IReadOnlyList<CssNumeric> Arguments { get; } = arguments;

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
    : CssNumeric(kind, minimum.HasPercent || value.HasPercent || maximum.HasPercent, 1 + minimum.Size + value.Size + maximum.Size)
{
    internal CssNumeric Minimum { get; } = minimum;

    internal CssNumeric Value { get; } = value;

    internal CssNumeric Maximum { get; } = maximum;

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
