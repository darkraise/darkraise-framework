namespace Darkraise.Imaging.Transforms;

public enum MeasureUnit : byte
{
    Pixels,
    Inches,
    Centimeters,
}

// FR-XFRM-02 px/in/cm ↔ PPI conversion; the one implementation shared by the Image Size dialog and
// rulers (doc 08, doc 12) so unit math never gets re-derived at the call site.
public static class UnitMath
{
    private const double CentimetersPerInch = 2.54;

    public static double PixelsToUnit(double px, MeasureUnit unit, double ppi) =>
        unit switch
        {
            MeasureUnit.Pixels => px,
            MeasureUnit.Inches => px / ppi,
            MeasureUnit.Centimeters => px / (ppi / CentimetersPerInch),
            _ => throw new ArgumentOutOfRangeException(
                nameof(unit),
                unit,
                "Unknown measurement unit."
            ),
        };

    public static double UnitToPixels(double value, MeasureUnit unit, double ppi) =>
        unit switch
        {
            MeasureUnit.Pixels => value,
            MeasureUnit.Inches => value * ppi,
            MeasureUnit.Centimeters => value * (ppi / CentimetersPerInch),
            _ => throw new ArgumentOutOfRangeException(
                nameof(unit),
                unit,
                "Unknown measurement unit."
            ),
        };
}
