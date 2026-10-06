using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Darkraise.Imaging.Editor.Controls;

/// <summary>
/// How a value field shows and reads a number (v0.32, D73): a unit, a fixed number of decimals, and whether
/// a two-sided value shows its sign. Output uses U+2212 for negatives; input accepts it or '-'.
/// </summary>
[SuppressMessage(
    "Naming",
    "CA1720:Identifier contains type name",
    Justification = "Signed reads as 'shows its sign' (+0.35, −12), the word the spec and every caller use; "
        + "it names no type here."
)]
public sealed record ValueFormat(
    string Unit = "",
    int Decimals = 0,
    bool Signed = false,
    double Scale = 1
)
{
    public static readonly ValueFormat Plain = new();
    public static readonly ValueFormat Pixels = new("px");
    public static readonly ValueFormat Percent = new("%");
    public static readonly ValueFormat PercentOfOne = new("%", Scale: 100);
    public static readonly ValueFormat Degrees = new("°", 1);

    private const char Minus = '\u2212';

    // Symbols hug the number ("100%", "12.5°"); words take a space ("48 px").
    private bool UnitHugs => Unit is "%" or "°";

    public string Format(double value)
    {
        double rounded = Math.Round(value * Scale, Decimals, MidpointRounding.AwayFromZero);
        if (rounded == 0)
            rounded = 0; // folds −0
        string number = Math.Abs(rounded)
            .ToString(
                "F" + Decimals.ToString(CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture
            );
        string sign =
            rounded < 0 ? Minus.ToString()
            : Signed && rounded > 0 ? "+"
            : "";
        string unit =
            Unit.Length == 0 ? ""
            : UnitHugs ? Unit
            : " " + Unit;
        return sign + number + unit;
    }

    public double? Parse(string text)
    {
        string t = text.Trim();
        if (Unit.Length > 0 && t.EndsWith(Unit, StringComparison.OrdinalIgnoreCase))
            t = t[..^Unit.Length].TrimEnd();
        t = t.Replace(Minus, '-');
        if (t.Length == 0)
            return null;
        const NumberStyles Styles =
            NumberStyles.AllowLeadingSign
            | NumberStyles.AllowDecimalPoint
            | NumberStyles.AllowExponent;
        if (
            !double.TryParse(t, Styles, CultureInfo.InvariantCulture, out double v)
            || !double.IsFinite(v)
        )
            return null;
        v /= Scale;
        return v == 0 ? 0 : v;
    }
}
