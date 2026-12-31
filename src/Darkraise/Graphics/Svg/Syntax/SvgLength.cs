namespace Darkraise.Graphics.Svg.Syntax;

internal enum SvgUnit
{
    None,
    Em,
    Ex,
    Px,
    In,
    Cm,
    Mm,
    Pt,
    Pc,
    Percent,
}

internal readonly record struct SvgLength(double Number, SvgUnit Unit)
{
    internal static SvgLength Percent(double number) => new(number, SvgUnit.Percent);

    internal static SvgLength Of(double number) => new(number, SvgUnit.None);

    internal static SvgLength? Parse(string text)
    {
        var reader = new SvgReader(text);
        return reader.TryReadLength(out SvgLength length) && reader.AtEnd ? length : null;
    }
}
