using Darkraise.Css.Cascade;
using Darkraise.Css.Values;

namespace Darkraise.Css.Motion;

/// <summary>What an effect does with the value below it (Web Animations §5.4).</summary>
internal enum MotionComposite : byte
{
    Replace,
    Add,
    Accumulate,
}

// A value put on top of the one below it (CSS Values 4 §3, Web Animations §5.2).
internal sealed partial class ValueInterpolation
{
    // Lists that grow with each effect of a stack stop here, and the last one replaces them.
    private const int MaxListItems = 1024;

    /// <summary>Puts a value on the one below; null for two that do not add up, of which the upper one stands alone.</summary>
    internal CssValue? Sum(CssProperty property, MotionValue below, MotionValue above, MotionComposite composite)
    {
        bool accumulates = composite == MotionComposite.Accumulate;
        switch (property.Name)
        {
            case "visibility" or "display" or "aspect-ratio" or "clip-path":
                return null;
            case "transform":
                return (accumulates ? SumOfTransforms(below, above) : null) ?? Joined(below, above, CssSeparator.Space);
            case "translate":
                return SumOfThree(below.Value, above.Value, CssNumeric.Zero, Plus);
            case "scale":
                return SumOfThree(below.Value, above.Value, CssNumeric.Number(1), Times);
            case "rotate":
                return Plus(OrAngle(below.Value), OrAngle(above.Value));
            case "box-shadow" or "text-shadow":
                return accumulates ? SumOfShadows(below, above) : Joined(below, above, CssSeparator.Comma);
            case "filter" or "backdrop-filter":
                return accumulates ? SumOfFilters(below, above) : Joined(below, above, CssSeparator.Space);
            case "letter-spacing" or "word-spacing":
                return Plus(OrZero(below.Value), OrZero(above.Value));
            case var name when Discrete.Contains(name):
                return null;
            default:
                return SumOf(below, above, Signed.Contains(property.Name));
        }
    }

    private CssValue? SumOf(MotionValue below, MotionValue above, bool isSigned)
    {
        switch (below.Value, above.Value)
        {
            case (CssNumeric, CssNumeric):
                return Limited(Plus(below.Value, above.Value));
            case (CssColorValue, CssColorValue):
                return Plus(below.Style.ResolveColor(below.Value), above.Style.ResolveColor(above.Value));
            case (CssPosition a, CssPosition b):
                return Plus(a.X, b.X) is { } x && Plus(a.Y, b.Y) is { } y ? new CssPosition(x, y) : null;
            case (CssValueList a, CssValueList b) when a.Separator == b.Separator && a.Items.Count == b.Items.Count:
                meter?.Step(a.Items.Count);
                var items = new CssValue[a.Items.Count];
                for (int i = 0; i < items.Length; i++)
                {
                    if (SumOf(below with { Value = a.Items[i] }, above with { Value = b.Items[i] }, isSigned) is not { } item)
                        return null;
                    items[i] = item;
                }
                return new CssValueList(items, a.Separator);
            default:
                return null;
        }

        CssNumeric? Limited(CssNumeric? number) => isSigned ? number : NotNegative(number);
    }

    private CssNumeric? Plus(CssValue below, CssValue above)
    {
        if (below is not CssNumeric a || above is not CssNumeric b)
            return null;
        if (IsLength(a.Kind) && IsLength(b.Kind) && Linear(a) is { } x && Linear(b) is { } y)
        {
            (double pixels, double percent) = (x.Pixels + y.Pixels, x.Percent + y.Percent);
            return !a.HasPercent && !b.HasPercent ? CssNumeric.Px(pixels)
                : x.Pixels == 0 && y.Pixels == 0 ? CssNumeric.Percent(percent)
                : new CssNumericSum([CssNumeric.Percent(percent), CssNumeric.Px(pixels)], CssNumericKind.LengthPercentage);
        }
        if (a is CssNumericLiteral l && b is CssNumericLiteral r)
        {
            (double value, CssUnit unit) left = CssUnits.Canonical(l.Value, l.Unit);
            (double value, CssUnit unit) right = CssUnits.Canonical(r.Value, r.Unit);
            if (left.unit == right.unit)
                return new CssNumericLiteral(left.value + right.value, left.unit);
        }
        if (IsLength(a.Kind) != IsLength(b.Kind) || !IsLength(a.Kind) && a.Kind != b.Kind || a.Size + b.Size > MaxTerms)
            return null;
        return new CssNumericSum([a, b], a.Kind == b.Kind ? a.Kind : CssNumericKind.LengthPercentage);
    }

    private static CssNumericLiteral? Times(CssValue below, CssValue above) =>
        below is CssNumericLiteral a && above is CssNumericLiteral b ? CssNumeric.Number(a.Value * b.Value) : null;

    // Numbers whose 1 does nothing: 1.5 on 2 is 2.5.
    private static CssNumericLiteral? PlusOverOne(CssValue below, CssValue above) =>
        below is CssNumericLiteral a && above is CssNumericLiteral b ? CssNumeric.Number(a.Value + b.Value - 1) : null;

    private static CssAbsoluteColor Plus(CssColor below, CssColor above)
    {
        double alpha = Math.Min(1, below.A + above.A);
        if (alpha <= 0)
            return CssAbsoluteColor.Transparent;
        double Channel(double a, double b) => Math.Clamp((a * below.A + b * above.A) / alpha, 0, 1);
        return new CssAbsoluteColor(
            new CssColor(Channel(below.R, above.R), Channel(below.G, above.G), Channel(below.B, above.B), alpha)
        );
    }

    private static CssValue? SumOfThree(
        CssValue below,
        CssValue above,
        CssNumeric identity,
        Func<CssValue, CssValue, CssNumeric?> sum
    )
    {
        (IReadOnlyList<CssValue>? a, IReadOnlyList<CssValue>? b) = (
            (below as CssValueList)?.Items,
            (above as CssValueList)?.Items
        );
        if (a is null || b is null)
            return a is null ? above : below;
        var parts = new CssValue[3];
        for (int i = 0; i < parts.Length; i++)
        {
            if (sum(i < a.Count ? a[i] : identity, i < b.Count ? b[i] : identity) is not { } part)
                return null;
            parts[i] = part;
        }
        return new CssValueList(parts, CssSeparator.Space);
    }

    // One list behind the other. A colour that is the text's is that of the effect it is from.
    private CssValue? Joined(MotionValue below, MotionValue above, CssSeparator separator)
    {
        if (below.Value is not CssValueList a)
            return above.Value;
        if (above.Value is not CssValueList b)
            return below.Value;
        int count = a.Items.Count + b.Items.Count;
        if (count > MaxListItems)
            return null;
        meter?.Step(count);
        return new CssValueList(
            [.. a.Items.Select(item => Resolved(item, below.Style)), .. b.Items.Select(item => Resolved(item, above.Style))],
            separator
        );
    }

    private static CssValue Resolved(CssValue item, ComputedStyle style) =>
        item switch
        {
            CssShadow shadow => new CssShadow(
                shadow.OffsetX,
                shadow.OffsetY,
                shadow.Blur,
                shadow.Spread,
                new CssAbsoluteColor(style.ResolveColor(shadow.Color)),
                shadow.Inset
            ),
            CssFunctionValue { Name: "drop-shadow", Arguments: [CssShadow dropped] } => new CssFunctionValue(
                "drop-shadow",
                [Resolved(dropped, style)]
            ),
            _ => item,
        };

    private CssValueList? SumOfShadows(MotionValue below, MotionValue above)
    {
        IReadOnlyList<CssValue> a = (below.Value as CssValueList)?.Items ?? [];
        IReadOnlyList<CssValue> b = (above.Value as CssValueList)?.Items ?? [];
        int count = Math.Max(a.Count, b.Count);
        if (count == 0)
            return null;
        meter?.Step(count);
        var shadows = new CssValue[count];
        for (int i = 0; i < count; i++)
        {
            if (
                SumOfShadow(
                    below with
                    {
                        Value = i < a.Count ? a[i] : Without((CssShadow)b[i]),
                    },
                    above with
                    {
                        Value = i < b.Count ? b[i] : Without((CssShadow)a[i]),
                    }
                )
                is not { } shadow
            )
                return null;
            shadows[i] = shadow;
        }
        return new CssValueList(shadows, CssSeparator.Comma);
    }

    private CssShadow? SumOfShadow(MotionValue below, MotionValue above)
    {
        (var a, var b) = ((CssShadow)below.Value, (CssShadow)above.Value);
        return
            a.Inset == b.Inset
            && Plus(a.OffsetX, b.OffsetX) is { } offsetX
            && Plus(a.OffsetY, b.OffsetY) is { } offsetY
            && NotNegative(Plus(a.Blur, b.Blur)) is { } blur
            && Plus(a.Spread, b.Spread) is { } spread
            ? new CssShadow(
                offsetX,
                offsetY,
                blur,
                spread,
                Plus(below.Style.ResolveColor(a.Color), above.Style.ResolveColor(b.Color)),
                a.Inset
            )
            : null;
    }

    private CssValueList? SumOfFilters(MotionValue below, MotionValue above)
    {
        IReadOnlyList<CssValue> a = (below.Value as CssValueList)?.Items ?? [];
        IReadOnlyList<CssValue> b = (above.Value as CssValueList)?.Items ?? [];
        int count = Math.Max(a.Count, b.Count);
        if (count == 0)
            return null;
        meter?.Step(count);
        var filters = new CssValue[count];
        for (int i = 0; i < count; i++)
        {
            (var x, var y) = (i < a.Count ? (CssFunctionValue)a[i] : null, i < b.Count ? (CssFunctionValue)b[i] : null);
            string name = (x ?? y)!.Name;
            if (x is not null && y is not null && y.Name != name)
                return null;
            CssValue? value =
                name == "drop-shadow"
                    ? SumOfShadow(
                        below with
                        {
                            Value = x is null ? Without(DroppedBy(y!)) : DroppedBy(x),
                        },
                        above with
                        {
                            Value = y is null ? Without(DroppedBy(x!)) : DroppedBy(y),
                        }
                    )
                : name is "blur" or "hue-rotate" or "grayscale" or "sepia" or "invert"
                    ? Plus(AmountOf(name, x), AmountOf(name, y))
                : PlusOverOne(AmountOf(name, x), AmountOf(name, y));
            if (value is null)
                return null;
            filters[i] = new CssFunctionValue(
                name,
                [value is CssNumeric number && name != "hue-rotate" ? NotNegative(number)! : value]
            );
        }
        return new CssValueList(filters, CssSeparator.Space);
    }

    // Function by function, and null where two are of different kinds: one list then follows the other.
    private CssValueList? SumOfTransforms(MotionValue below, MotionValue above)
    {
        IReadOnlyList<CssValue> a = (below.Value as CssValueList)?.Items ?? [];
        IReadOnlyList<CssValue> b = (above.Value as CssValueList)?.Items ?? [];
        int count = Math.Max(a.Count, b.Count);
        if (count == 0)
            return null;
        meter?.Step(count);
        var functions = new CssValue[count];
        for (int i = 0; i < count; i++)
        {
            CssFunctionValue? x = i < a.Count ? TransformFunctions.Primitive((CssFunctionValue)a[i]) : null;
            CssFunctionValue? y = i < b.Count ? TransformFunctions.Primitive((CssFunctionValue)b[i]) : null;
            x ??= TransformFunctions.Identity(y!);
            y ??= TransformFunctions.Identity(x);
            if (x.Name != y.Name || x.Name == "matrix" || x.Arguments.Count != y.Arguments.Count)
                return null;
            var arguments = new CssValue[x.Arguments.Count];
            for (int k = 0; k < arguments.Length; k++)
            {
                if (
                    (x.Name == "scale" ? PlusOverOne(x.Arguments[k], y.Arguments[k]) : Plus(x.Arguments[k], y.Arguments[k]))
                    is not { } argument
                )
                    return null;
                arguments[k] = argument;
            }
            functions[i] = new CssFunctionValue(x.Name, arguments);
        }
        return new CssValueList(functions, CssSeparator.Space);
    }
}
