namespace Darkraise.Css.Values;

/// <summary>The units of D3's subset; <see cref="None"/> is a plain number.</summary>
internal enum CssUnit : byte
{
    None,
    Percent,
    Px,
    Pt,
    Pc,
    In,
    Cm,
    Mm,
    Q,
    Em,
    Rem,
    Ex,
    Ch,
    Lh,
    Rlh,
    Vw,
    Vh,
    Vmin,
    Vmax,
    Cqw,
    Cqh,
    Cqi,
    Cqb,
    Cqmin,
    Cqmax,
    Fr,
    Deg,
    Rad,
    Grad,
    Turn,
    S,
    Ms,
}

/// <summary>What a numeric value measures, as CSS Values types it.</summary>
internal enum CssNumericKind : byte
{
    Number,
    Percentage,
    Length,

    // A length with a percentage that is resolved against a basis only layout knows.
    LengthPercentage,
    Angle,
    Time,
    Flex,
}

internal static class CssUnits
{
    // The dynamic, small and large viewport units are the viewport units, since the page's viewport never changes
    // size with browser chrome.
    private static readonly Dictionary<string, CssUnit> ByName = new(StringComparer.OrdinalIgnoreCase)
    {
        ["px"] = CssUnit.Px,
        ["pt"] = CssUnit.Pt,
        ["pc"] = CssUnit.Pc,
        ["in"] = CssUnit.In,
        ["cm"] = CssUnit.Cm,
        ["mm"] = CssUnit.Mm,
        ["q"] = CssUnit.Q,
        ["em"] = CssUnit.Em,
        ["rem"] = CssUnit.Rem,
        ["ex"] = CssUnit.Ex,
        ["ch"] = CssUnit.Ch,
        ["lh"] = CssUnit.Lh,
        ["rlh"] = CssUnit.Rlh,
        ["vw"] = CssUnit.Vw,
        ["vh"] = CssUnit.Vh,
        ["vmin"] = CssUnit.Vmin,
        ["vmax"] = CssUnit.Vmax,
        ["dvw"] = CssUnit.Vw,
        ["svw"] = CssUnit.Vw,
        ["lvw"] = CssUnit.Vw,
        ["dvh"] = CssUnit.Vh,
        ["svh"] = CssUnit.Vh,
        ["lvh"] = CssUnit.Vh,
        ["dvmin"] = CssUnit.Vmin,
        ["svmin"] = CssUnit.Vmin,
        ["lvmin"] = CssUnit.Vmin,
        ["dvmax"] = CssUnit.Vmax,
        ["svmax"] = CssUnit.Vmax,
        ["lvmax"] = CssUnit.Vmax,
        ["cqw"] = CssUnit.Cqw,
        ["cqh"] = CssUnit.Cqh,
        ["cqi"] = CssUnit.Cqi,
        ["cqb"] = CssUnit.Cqb,
        ["cqmin"] = CssUnit.Cqmin,
        ["cqmax"] = CssUnit.Cqmax,
        ["fr"] = CssUnit.Fr,
        ["deg"] = CssUnit.Deg,
        ["rad"] = CssUnit.Rad,
        ["grad"] = CssUnit.Grad,
        ["turn"] = CssUnit.Turn,
        ["s"] = CssUnit.S,
        ["ms"] = CssUnit.Ms,
    };

    internal static bool TryParse(string name, out CssUnit unit) => ByName.TryGetValue(name, out unit);

    // Whether a unit was written by its own name, not by another it stands for (dvh for vh).
    internal static bool IsCommonName(string name, CssUnit unit) =>
        name.Equals(unit.ToString(), StringComparison.OrdinalIgnoreCase);

    internal static CssNumericKind KindOf(CssUnit unit) =>
        unit switch
        {
            CssUnit.None => CssNumericKind.Number,
            CssUnit.Percent => CssNumericKind.Percentage,
            CssUnit.Fr => CssNumericKind.Flex,
            CssUnit.Deg or CssUnit.Rad or CssUnit.Grad or CssUnit.Turn => CssNumericKind.Angle,
            CssUnit.S or CssUnit.Ms => CssNumericKind.Time,
            _ => CssNumericKind.Length,
        };

    // Absolute units become px, deg and s, so like terms of a sum fold together; relative units stay.
    internal static (double Value, CssUnit Unit) Canonical(double value, CssUnit unit) =>
        unit switch
        {
            CssUnit.Pt => (value * 96 / 72, CssUnit.Px),
            CssUnit.Pc => (value * 16, CssUnit.Px),
            CssUnit.In => (value * 96, CssUnit.Px),
            CssUnit.Cm => (value * 96 / 2.54, CssUnit.Px),
            CssUnit.Mm => (value * 96 / 25.4, CssUnit.Px),
            CssUnit.Q => (value * 96 / 101.6, CssUnit.Px),
            CssUnit.Rad => (value * 180 / Math.PI, CssUnit.Deg),
            CssUnit.Grad => (value * 0.9, CssUnit.Deg),
            CssUnit.Turn => (value * 360, CssUnit.Deg),
            CssUnit.Ms => (value / 1000, CssUnit.S),
            _ => (value, unit),
        };
}
