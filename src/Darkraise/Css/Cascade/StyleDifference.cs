using Darkraise.Css.Selectors;
using Darkraise.Css.Values;

namespace Darkraise.Css.Cascade;

/// <summary>What a changed computed style asks for, each one more than the one before.</summary>
internal enum StyleImpact : byte
{
    // Nothing a page shows.
    None,

    // The boxes stay as they are and are painted anew.
    Paint,

    // The boxes stay where they are and reach over another area: how far their containers scroll changes.
    Overflow,

    Layout,
}

/// <summary>
/// How often the styles of a document changed what each kind of update makes anew: a difference in one is one in those
/// before it too.
/// </summary>
internal readonly record struct StyleVersions(int Paint, int Overflow, int Layout)
{
    internal StyleVersions After(StyleImpact impact) =>
        new(
            Paint + (impact >= StyleImpact.Paint ? 1 : 0),
            Overflow + (impact >= StyleImpact.Overflow ? 1 : 0),
            Layout + (impact >= StyleImpact.Layout ? 1 : 0)
        );
}

/// <summary>Compares computed styles, the properties each by what reads it (<see cref="CssProperty.Impact"/>).</summary>
internal static class StyleDifference
{
    // This many properties count as a step.
    private const int PropertiesPerStep = 32;

    private static readonly CssProperty[] Transforms =
    [
        .. new[] { "transform", "translate", "rotate", "scale", "filter", "backdrop-filter" }.Select(name =>
            CssProperties.Find(name)!
        ),
    ];

    private static readonly CssProperty[] BorderColors =
    [
        .. new[] { "top", "right", "bottom", "left" }.Select(side => CssProperties.Find($"border-{side}-color")!),
    ];

    private static readonly CssProperty BorderCollapse = CssProperties.Find("border-collapse")!;
    private static readonly CssProperty Display = CssProperties.Find("display")!;

    internal static StyleImpact Of(ComputedStyle before, ComputedStyle after, ISelectorMeter? meter)
    {
        if (ReferenceEquals(before, after))
            return StyleImpact.None;
        meter?.Step(CssProperties.Longhands.Length / PropertiesPerStep);
        // What percentages and lengths left in the values resolve against, and what no property says.
        if (
            before.Lengths != after.Lengths
            || before.OriginallyInline != after.OriginallyInline
            || before.BlockifiesChildren != after.BlockifiesChildren
            || before.HasOwnMarginTop != after.HasOwnMarginTop
            || before.HasOwnMarginBottom != after.HasOwnMarginBottom
        )
            return StyleImpact.Layout;
        StyleImpact impact =
            before.UsesDarkScheme != after.UsesDarkScheme
            || before.KeepsControlFrame != after.KeepsControlFrame
            || before.DeclaredPlacing != after.DeclaredPlacing
                ? StyleImpact.Paint
                : StyleImpact.None;
        foreach (CssProperty property in CssProperties.Longhands)
            if (property.Impact > impact && !Same(before.Get(property), after.Get(property), meter))
            {
                impact = property.Impact;
                if (impact == StyleImpact.Layout)
                    return impact;
            }
        if (impact >= StyleImpact.Paint && IsCollapsedPart(after) && BordersDiffer(before, after, meter))
            return StyleImpact.Layout;
        // A transformed or filtered box holds the absolute and fixed boxes inside it.
        if (impact == StyleImpact.Overflow && IsTransformed(before) != IsTransformed(after))
            return StyleImpact.Layout;
        if (before.FileButton is null && after.FileButton is null)
            return impact;
        return before.FileButton is { } old && after.FileButton is { } now
            ? Max(impact, Of(old, now, meter))
            : StyleImpact.Layout;
    }

    internal static StyleImpact Max(StyleImpact a, StyleImpact b) => a > b ? a : b;

    // A table joins its collapsed borders, of columns too, by their colours as it is laid out.
    private static bool IsCollapsedPart(ComputedStyle style) =>
        style.Get(BorderCollapse) is CssKeyword { Name: "collapse" }
        && style.Get(Display) is CssKeyword { Name: var display }
        && (display == "inline-table" || display.StartsWith("table", StringComparison.Ordinal));

    private static bool BordersDiffer(ComputedStyle before, ComputedStyle after, ISelectorMeter? meter) =>
        before.Color != after.Color
        || before.UsesDarkScheme != after.UsesDarkScheme
        || Array.Exists(BorderColors, property => !Same(before.Get(property), after.Get(property), meter));

    private static bool IsTransformed(ComputedStyle style) =>
        Array.Exists(Transforms, property => style.Get(property) is not CssKeyword { Name: "none" });

    // Whether two values of a property say the same. Values nest no deeper than the parser lets them.
    internal static bool Same(CssValue? a, CssValue? b, ISelectorMeter? meter)
    {
        if (ReferenceEquals(a, b))
            return true;
        if (a is null || b is null)
            return false;
        return (a, b) switch
        {
            (CssNumeric x, CssNumeric y) => SameNumbers(x, y, meter),
            (CssAbsoluteColor x, CssAbsoluteColor y) => x.Color == y.Color,
            (CssColorMix x, CssColorMix y) => x.IsAs(y) && Same(x.First, y.First, meter) && Same(x.Second, y.Second, meter),
            (CssLightDark x, CssLightDark y) => Same(x.Light, y.Light, meter) && Same(x.Dark, y.Dark, meter),
            (CssValueList x, CssValueList y) => x.Separator == y.Separator && Same(x.Items, y.Items, meter),
            (CssFunctionValue x, CssFunctionValue y) => x.Name == y.Name && Same(x.Arguments, y.Arguments, meter),
            (CssString x, CssString y) => x.Text == y.Text,
            (CssUrl x, CssUrl y) => x.Address == y.Address && x.Sheet == y.Sheet && Same(x.Set, y.Set, meter),
            (CssCustomIdent x, CssCustomIdent y) => x.Name == y.Name,
            (CssPosition x, CssPosition y) => Same(x.X, y.X, meter) && Same(x.Y, y.Y, meter),
            (CssShadow x, CssShadow y) => x.Inset == y.Inset
                && Same(x.OffsetX, y.OffsetX, meter)
                && Same(x.OffsetY, y.OffsetY, meter)
                && Same(x.Blur, y.Blur, meter)
                && Same(x.Spread, y.Spread, meter)
                && Same(x.Color, y.Color, meter),
            (CssGradient x, CssGradient y) => SameGradients(x, y, meter) && Same(x.Set, y.Set, meter),
            (CssImageSet x, CssImageSet y) => SameSets(x, y, meter),
            _ => false,
        };
    }

    private static bool SameNumbers(CssNumeric a, CssNumeric b, ISelectorMeter? meter) =>
        a.Written == b.Written
        && (a, b) switch
        {
            (CssNumericLiteral x, CssNumericLiteral y) => x.Value.Equals(y.Value) && x.Unit == y.Unit,
            (CssNumericSum x, CssNumericSum y) => x.Kind == y.Kind && Same(x.Terms, y.Terms, meter),
            (CssNumericProduct x, CssNumericProduct y) => x.Factor.Equals(y.Factor) && Same(x.Term, y.Term, meter),
            (CssNumericMinMax x, CssNumericMinMax y) => x.IsMax == y.IsMax && Same(x.Arguments, y.Arguments, meter),
            (CssNumericFunction x, CssNumericFunction y) => x.Function == y.Function && Same(x.Arguments, y.Arguments, meter),
            (CssNumericClamp x, CssNumericClamp y) => Same(x.Minimum, y.Minimum, meter)
                && Same(x.Value, y.Value, meter)
                && Same(x.Maximum, y.Maximum, meter),
            _ => false,
        };

    private static bool SameSets(CssImageSet a, CssImageSet b, ISelectorMeter? meter)
    {
        if (a.Options.Count != b.Options.Count)
            return false;
        meter?.Step(a.Options.Count);
        for (int i = 0; i < a.Options.Count; i++)
            if (
                (a.Options[i].Written, a.Options[i].Type) != (b.Options[i].Written, b.Options[i].Type)
                || !Same(a.Options[i].Image, b.Options[i].Image, meter)
            )
                return false;
        return true;
    }

    private static bool SameGradients(CssGradient a, CssGradient b, ISelectorMeter? meter)
    {
        if (
            (a.Kind, a.Repeating, a.SideX, a.SideY, a.JoinsCorners, a.Circle, a.SizeKeyword)
                != (b.Kind, b.Repeating, b.SideX, b.SideY, b.JoinsCorners, b.Circle, b.SizeKeyword)
            || a.Stops.Count != b.Stops.Count
            || !Same(a.Angle, b.Angle, meter)
            || !Same(a.RadiusX, b.RadiusX, meter)
            || !Same(a.RadiusY, b.RadiusY, meter)
            || !Same(a.Position, b.Position, meter)
        )
            return false;
        meter?.Step(a.Stops.Count);
        for (int i = 0; i < a.Stops.Count; i++)
            if (!Same(a.Stops[i].Color, b.Stops[i].Color, meter) || !Same(a.Stops[i].Position, b.Stops[i].Position, meter))
                return false;
        return true;
    }

    private static bool Same(IReadOnlyList<CssValue> a, IReadOnlyList<CssValue> b, ISelectorMeter? meter)
    {
        if (ReferenceEquals(a, b))
            return true;
        if (a.Count != b.Count)
            return false;
        meter?.Step(a.Count);
        for (int i = 0; i < a.Count; i++)
            if (!Same(a[i], b[i], meter))
                return false;
        return true;
    }
}
