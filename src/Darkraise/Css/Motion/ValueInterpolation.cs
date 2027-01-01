using Darkraise.Css.Cascade;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;

namespace Darkraise.Css.Motion;

/// <summary>A computed value with the style it is of, whose colour <c>currentColor</c> stands for.</summary>
internal readonly record struct MotionValue(CssValue Value, ComputedStyle Style);

/// <summary>
/// The value between two computed values of a property (CSS Values 4 §3, Web Animations §5): numbers, lengths with
/// percentages, colours, transforms, shadows and shapes of the same functions.
/// </summary>
internal sealed class ValueInterpolation(ISelectorMeter? meter)
{
    // A calc() that no sum of a length and a percentage stands for stays a formula, up to this many terms.
    private const int MaxTerms = 32;

    private static readonly HashSet<string> Integers = ["z-index", "order"];

    // Their numbers count things or name lines: there is nothing between two of them.
    private static readonly HashSet<string> Discrete =
    [
        "-webkit-line-clamp",
        "content",
        "counter-increment",
        "counter-reset",
        "counter-set",
        "cursor",
        "font-feature-settings",
        "grid-column-end",
        "grid-column-start",
        "grid-row-end",
        "grid-row-start",
        "grid-template-areas",
    ];

    // What an easing that goes past its ends takes below zero as well.
    private static readonly HashSet<string> Signed =
    [
        "margin-top",
        "margin-right",
        "margin-bottom",
        "margin-left",
        "top",
        "right",
        "bottom",
        "left",
        "letter-spacing",
        "word-spacing",
        "text-indent",
        "text-underline-offset",
        "vertical-align",
        "z-index",
        "order",
        "outline-offset",
        "transform",
        "translate",
        "rotate",
        "scale",
        "transform-origin",
        "perspective-origin",
        "object-position",
        "background-position-x",
        "background-position-y",
        "background-position",
        "stroke-dashoffset",
        "x",
        "y",
        "cx",
        "cy",
    ];

    // The value at a part of the way, which an easing takes past 0 and 1; null when the two are of different kinds, which
    // change at once.
    internal CssValue? At(CssProperty property, MotionValue from, MotionValue to, double progress)
    {
        CssValue? value = property.Name switch
        {
            "visibility" or "display" => Shown(property.Name == "display" ? "none" : "hidden", from.Value, to.Value, progress),
            "transform" => Transforms(from, to, progress),
            "translate" => Three(from.Value, to.Value, isScale: false, progress),
            "scale" => Three(from.Value, to.Value, isScale: true, progress),
            "rotate" => Mix(OrAngle(from.Value), OrAngle(to.Value), progress),
            "box-shadow" or "text-shadow" => Shadows(from, to, progress),
            "filter" or "backdrop-filter" => Filters(from, to, progress),
            "letter-spacing" or "word-spacing" => Mix(OrZero(from.Value), OrZero(to.Value), progress),
            "aspect-ratio" => Ratio(from, to, progress),
            "clip-path" => Shape(from, to, progress),
            _ when Discrete.Contains(property.Name) => StyleDifference.Same(from.Value, to.Value, meter) ? from.Value : null,
            _ => Between(from, to, progress, Signed.Contains(property.Name)),
        };
        if (value is not CssNumericLiteral number)
            return value;
        if (property.Name is "opacity" or "fill-opacity" or "stroke-opacity")
            return CssNumeric.Number(Math.Clamp(number.Value, 0, 1));
        return Integers.Contains(property.Name) ? CssNumeric.Number(Math.Floor(number.Value + 0.5)) : number;
    }

    private static CssNumeric? NotNegative(CssNumeric? number) =>
        number switch
        {
            null or CssNumericLiteral { Value: >= 0 } => number,
            CssNumericLiteral below => new CssNumericLiteral(0, below.Unit),
            _ => new CssNumericMinMax(isMax: true, [CssNumeric.Zero, number], number.Kind),
        };

    // CSS Values 4 §5.7: by the logarithm of the ratio, so that 1/2 to 2/1 is 1/1 halfway. A degenerate one changes at once.
    private CssValue? Ratio(MotionValue from, MotionValue to, double progress)
    {
        if (StyleDifference.Same(from.Value, to.Value, meter))
            return from.Value;
        (CssValueList? a, CssValueList? b) = (from.Value as CssValueList, to.Value as CssValueList);
        bool isAuto = a?.Separator == CssSeparator.Space;
        if (a is null || b is null || a.Separator != b.Separator)
            return null;
        if (Of(isAuto ? a.Items[1] : a) is not { } start || Of(isAuto ? b.Items[1] : b) is not { } end)
            return null;
        double between = Math.Exp(Mix(Math.Log(start), Math.Log(end), progress));
        if (!double.IsFinite(between) || between == 0)
            return null;
        var ratio = new CssValueList([CssNumeric.Number(between), CssNumeric.Number(1)], CssSeparator.Slash);
        return isAuto ? new CssValueList([a.Items[0], ratio], CssSeparator.Space) : ratio;

        static double? Of(CssValue value) =>
            value is CssValueList { Items: [CssNumericLiteral { Value: > 0 } width, CssNumericLiteral { Value: > 0 } height] }
            && width.Value / height.Value is > 0 and < double.PositiveInfinity and var ratio
                ? ratio
                : null;
    }

    // inset(), whose corners are square where it does not say, and never less than that.
    private CssValue? Shape(MotionValue from, MotionValue to, double progress)
    {
        if (
            from.Value is CssFunctionValue { Name: "circle" or "ellipse" } x
            && to.Value is CssFunctionValue y
            && x.Name == y.Name
        )
            return Between(
                @from with
                {
                    Value = WithCentre(x, y),
                },
                to with
                {
                    Value = WithCentre(y, x),
                },
                progress,
                isSigned: false
            );
        if (from.Value is not CssFunctionValue { Name: "inset" } a || to.Value is not CssFunctionValue { Name: "inset" } b)
            return Between(from, to, progress, isSigned: true);
        if (StyleDifference.Same(a, b, meter))
            return a;
        if (Part(a.Arguments[0], b.Arguments[0], isSigned: true) is not { } offsets)
            return null;
        if (a.Arguments.Count == 1 && b.Arguments.Count == 1)
            return new CssFunctionValue("inset", [offsets]);
        return Part(CornersOf(a), CornersOf(b), isSigned: false) is { } corners
            ? new CssFunctionValue("inset", [offsets, corners])
            : null;

        CssValue? Part(CssValue x, CssValue y, bool isSigned) =>
            Between(@from with { Value = x }, to with { Value = y }, progress, isSigned);

        static CssValue CornersOf(CssFunctionValue inset) => inset.Arguments.Count > 1 ? inset.Arguments[1] : Square;

        static CssFunctionValue WithCentre(CssFunctionValue own, CssFunctionValue other) =>
            own.Arguments.Count < other.Arguments.Count
                ? new CssFunctionValue(own.Name, [own.Arguments[0], CssPosition.Center])
                : own;
    }

    private static readonly CssValueList Square = new(
        [.. Enumerable.Repeat(new CssValueList([CssNumeric.Zero, CssNumeric.Zero], CssSeparator.Space), 4)],
        CssSeparator.Space
    );

    // Values that say the same are the same all the way, those of a kind that is not interpolated included.
    private CssValue? Between(MotionValue from, MotionValue to, double progress, bool isSigned)
    {
        if (StyleDifference.Same(from.Value, to.Value, meter) && from.Value is not CssColorValue)
            return from.Value;
        switch (from.Value, to.Value)
        {
            case (CssNumeric a, CssNumeric b):
                return Limited(Mix(a, b, progress));
            case (CssColorValue, CssColorValue):
                return Mix(from.Style.ResolveColor(from.Value), to.Style.ResolveColor(to.Value), progress);
            case (CssPosition a, CssPosition b):
                return Limited(Mix(a.X, b.X, progress)) is { } x && Limited(Mix(a.Y, b.Y, progress)) is { } y
                    ? new CssPosition(x, y)
                    : null;
            case (CssValueList a, CssValueList b) when a.Separator == b.Separator:
                return Items(a.Items, b.Items) is { } items ? new CssValueList(items, a.Separator) : null;
            // Two repeat() of a grid pair up only when they repeat as often.
            case (CssFunctionValue { Name: "repeat" } a, CssFunctionValue { Name: "repeat" } b)
                when !StyleDifference.Same(a.Arguments[0], b.Arguments[0], meter):
                return null;
            case (CssFunctionValue a, CssFunctionValue b) when a.Name == b.Name && !IsImage(a.Name):
                return Items(a.Arguments, b.Arguments) is { } arguments ? new CssFunctionValue(a.Name, arguments) : null;
            default:
                return null;
        }

        CssNumeric? Limited(CssNumeric? number) => isSigned || progress is >= 0 and <= 1 ? number : NotNegative(number);

        CssValue[]? Items(IReadOnlyList<CssValue> a, IReadOnlyList<CssValue> b)
        {
            if (a.Count != b.Count)
                return null;
            meter?.Step(a.Count);
            var items = new CssValue[a.Count];
            for (int i = 0; i < items.Length; i++)
            {
                if (Between(@from with { Value = a[i] }, to with { Value = b[i] }, progress, isSigned) is not { } item)
                    return null;
                items[i] = item;
            }
            return items;
        }
    }

    private static bool IsImage(string name) => name.Contains("image", StringComparison.Ordinal);

    // Something shown and nothing shown: shown all the way between.
    private static CssValue? Shown(string hidden, CssValue from, CssValue to, double progress)
    {
        bool isFromHidden = from is CssKeyword a && a.Name == hidden;
        bool isToHidden = to is CssKeyword b && b.Name == hidden;
        return isFromHidden == isToHidden ? null
            : progress <= 0 ? from
            : progress >= 1 ? to
            : isFromHidden ? to
            : from;
    }

    private static double Mix(double from, double to, double progress) => from + (to - from) * progress;

    private static CssAbsoluteColor Mix(CssColor from, CssColor to, double progress)
    {
        double alpha = Math.Clamp(Mix(from.A, to.A, progress), 0, 1);
        if (alpha == 0)
            return CssAbsoluteColor.Transparent;
        double Channel(double a, double b) => Math.Clamp(Mix(a * from.A, b * to.A, progress) / alpha, 0, 1);
        return new CssAbsoluteColor(new CssColor(Channel(from.R, to.R), Channel(from.G, to.G), Channel(from.B, to.B), alpha));
    }

    private CssNumeric? Mix(CssValue? from, CssValue? to, double progress)
    {
        if (from is not CssNumeric a || to is not CssNumeric b)
            return null;
        if (IsLength(a.Kind) && IsLength(b.Kind) && Linear(a) is { } x && Linear(b) is { } y)
        {
            double pixels = Mix(x.Pixels, y.Pixels, progress);
            double percent = Mix(x.Percent, y.Percent, progress);
            if (!a.HasPercent && !b.HasPercent)
                return CssNumeric.Px(pixels);
            if (x.Pixels == 0 && y.Pixels == 0)
                return CssNumeric.Percent(percent);
            return new CssNumericSum([CssNumeric.Percent(percent), CssNumeric.Px(pixels)], CssNumericKind.LengthPercentage);
        }
        if (a is CssNumericLiteral l && b is CssNumericLiteral r)
        {
            (double from, CssUnit unit) left = CssUnits.Canonical(l.Value, l.Unit);
            (double to, CssUnit unit) right = CssUnits.Canonical(r.Value, r.Unit);
            if (left.unit == right.unit)
                return new CssNumericLiteral(Mix(left.from, right.to, progress), left.unit);
        }
        if (IsLength(a.Kind) != IsLength(b.Kind) || !IsLength(a.Kind) && a.Kind != b.Kind || a.Size + b.Size > MaxTerms)
            return null;
        return new CssNumericSum(
            [new CssNumericProduct(a, 1 - progress), new CssNumericProduct(b, progress)],
            a.Kind == b.Kind ? a.Kind : CssNumericKind.LengthPercentage
        );
    }

    private static bool IsLength(CssNumericKind kind) =>
        kind is CssNumericKind.Length or CssNumericKind.LengthPercentage or CssNumericKind.Percentage;

    // A value as so many pixels and so many percent, so that a way that starts on another one's stays short.
    private (double Pixels, double Percent)? Linear(CssNumeric value)
    {
        meter?.Step(value.Size / 16);
        switch (value)
        {
            case CssNumericLiteral { Unit: CssUnit.Percent } percent:
                return (0, percent.Value);
            case CssNumericLiteral literal:
                (double length, CssUnit unit) = CssUnits.Canonical(literal.Value, literal.Unit);
                return unit == CssUnit.Px ? (length, 0) : null;
            case CssNumericProduct product:
                return Linear(product.Term) is { } term ? (term.Pixels * product.Factor, term.Percent * product.Factor) : null;
            case CssNumericSum sum:
                (double pixels, double percents) = (0, 0);
                foreach (CssNumeric part in sum.Terms)
                {
                    if (Linear(part) is not { } terms)
                        return null;
                    pixels += terms.Pixels;
                    percents += terms.Percent;
                }
                return (pixels, percents);
            default:
                return null;
        }
    }

    private static CssValue OrZero(CssValue value) => value is CssKeyword { Name: "normal" } ? CssNumeric.Zero : value;

    private static CssValue OrAngle(CssValue value) =>
        value is CssKeyword { Name: "none" } ? new CssNumericLiteral(0, CssUnit.Deg) : value;

    private CssValueList? Three(CssValue from, CssValue to, bool isScale, double progress)
    {
        CssNumeric identity = isScale ? CssNumeric.Number(1) : CssNumeric.Zero;
        (IReadOnlyList<CssValue>? a, IReadOnlyList<CssValue>? b) = ((from as CssValueList)?.Items, (to as CssValueList)?.Items);
        if (a is null && b is null)
            return null;
        var parts = new CssValue[3];
        for (int i = 0; i < parts.Length; i++)
        {
            if (Mix(a is null ? identity : a[i], b is null ? identity : b[i], progress) is not { } part)
                return null;
            parts[i] = part;
        }
        return new CssValueList(parts, CssSeparator.Space);
    }

    private CssValueList? Shadows(MotionValue from, MotionValue to, double progress)
    {
        IReadOnlyList<CssValue> a = (from.Value as CssValueList)?.Items ?? [];
        IReadOnlyList<CssValue> b = (to.Value as CssValueList)?.Items ?? [];
        int count = Math.Max(a.Count, b.Count);
        if (count == 0)
            return null;
        meter?.Step(count);
        var shadows = new CssValue[count];
        for (int i = 0; i < count; i++)
        {
            var x = (CssShadow)(i < a.Count ? a[i] : Without((CssShadow)b[i]));
            var y = (CssShadow)(i < b.Count ? b[i] : Without((CssShadow)a[i]));
            if (Shadow(@from with { Value = x }, to with { Value = y }, progress) is not { } shadow)
                return null;
            shadows[i] = shadow;
        }
        return new CssValueList(shadows, CssSeparator.Comma);
    }

    private CssShadow? Shadow(MotionValue from, MotionValue to, double progress)
    {
        (var x, var y) = ((CssShadow)from.Value, (CssShadow)to.Value);
        if (
            x.Inset != y.Inset
            || Mix(x.OffsetX, y.OffsetX, progress) is not { } offsetX
            || Mix(x.OffsetY, y.OffsetY, progress) is not { } offsetY
            || Mix(x.Blur, y.Blur, progress) is not { } blur
            || Mix(x.Spread, y.Spread, progress) is not { } spread
        )
            return null;
        if (blur is CssNumericLiteral { Value: < 0 })
            blur = CssNumeric.Zero;
        CssAbsoluteColor color = Mix(from.Style.ResolveColor(x.Color), to.Style.ResolveColor(y.Color), progress);
        return new CssShadow(offsetX, offsetY, blur, spread, color, x.Inset);
    }

    // Filter Effects 1 §12: function by function; one that the shorter list lacks is there without an effect.
    private CssValue? Filters(MotionValue from, MotionValue to, double progress)
    {
        IReadOnlyList<CssValue> a = (from.Value as CssValueList)?.Items ?? [];
        IReadOnlyList<CssValue> b = (to.Value as CssValueList)?.Items ?? [];
        int count = Math.Max(a.Count, b.Count);
        if (count == 0)
            return from.Value;
        meter?.Step(count);
        var filters = new CssValue[count];
        for (int i = 0; i < count; i++)
        {
            string name = ((CssFunctionValue)(i < a.Count ? a[i] : b[i])).Name;
            if (i < b.Count && ((CssFunctionValue)b[i]).Name != name)
                return null;
            CssValue? value =
                name == "drop-shadow"
                    ? Shadow(
                        @from with
                        {
                            Value = i < a.Count ? ShadowOf(a[i]) : Without(ShadowOf(b[i])),
                        },
                        to with
                        {
                            Value = i < b.Count ? ShadowOf(b[i]) : Without(ShadowOf(a[i])),
                        },
                        progress
                    )
                    : Mix(AmountOf(name, i < a.Count ? a[i] : null), AmountOf(name, i < b.Count ? b[i] : null), progress);
            if (value is null)
                return null;
            if (value is CssNumericLiteral amount)
            {
                double held = name == "hue-rotate" ? amount.Value : Math.Max(0, amount.Value);
                if (name is "grayscale" or "sepia" or "invert" or "opacity")
                    held = Math.Min(held, 1);
                value = new CssNumericLiteral(held, amount.Unit);
            }
            filters[i] = new CssFunctionValue(name, [value]);
        }
        return new CssValueList(filters, CssSeparator.Space);

        static CssShadow ShadowOf(CssValue filter) => (CssShadow)((CssFunctionValue)filter).Arguments[0];

        // A filter that is not there at all, and one written without its amount, which is 1.
        static CssNumeric AmountOf(string name, CssValue? filter)
        {
            if (filter is CssFunctionValue { Arguments: [CssNumeric given] })
                return given is CssNumericLiteral { Unit: CssUnit.Percent } percent
                    ? CssNumeric.Number(percent.Value / 100)
                    : given;
            return name switch
            {
                "blur" => CssNumeric.Zero,
                "hue-rotate" => new CssNumericLiteral(0, CssUnit.Deg),
                "grayscale" or "sepia" or "invert" when filter is null => CssNumeric.Number(0),
                _ => CssNumeric.Number(1),
            };
        }
    }

    private static CssShadow Without(CssShadow other) =>
        new(CssNumeric.Zero, CssNumeric.Zero, CssNumeric.Zero, CssNumeric.Zero, CssAbsoluteColor.Transparent, other.Inset);

    // CSS Transforms 1 §12: functions of the same kind pair up from the start; what is left is one matrix on each side.
    private CssValueList? Transforms(MotionValue from, MotionValue to, double progress)
    {
        IReadOnlyList<CssValue> a = (from.Value as CssValueList)?.Items ?? [];
        IReadOnlyList<CssValue> b = (to.Value as CssValueList)?.Items ?? [];
        int count = Math.Max(a.Count, b.Count);
        if (count == 0)
            return null;
        meter?.Step(count);
        var functions = new List<CssValue>(count);
        for (int i = 0; i < count; i++)
        {
            CssFunctionValue? x = i < a.Count ? TransformFunctions.Primitive((CssFunctionValue)a[i]) : null;
            CssFunctionValue? y = i < b.Count ? TransformFunctions.Primitive((CssFunctionValue)b[i]) : null;
            x ??= TransformFunctions.Identity(y!);
            y ??= TransformFunctions.Identity(x);
            if (x.Name != y.Name || x.Name == "matrix")
            {
                if (
                    TransformFunctions.Matrix(a, i, from.Style.Lengths) is not { } start
                    || TransformFunctions.Matrix(b, i, to.Style.Lengths) is not { } end
                )
                    return null;
                functions.Add(TransformFunctions.Mix(start, end, progress));
                break;
            }
            if (Between(@from with { Value = x }, to with { Value = y }, progress, isSigned: true) is not { } function)
                return null;
            functions.Add(function);
        }
        return new CssValueList(functions, CssSeparator.Space);
    }
}
