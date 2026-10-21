using System.Collections.Immutable;
using System.Globalization;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// What a drag is doing, as label and value pairs the canvas shows on a plate beside the cursor (spec §7.7).
/// A tool builds one per read; the canvas never caches it.
/// </summary>
public sealed record CanvasReadout(ImmutableArray<(string Label, string Value)> Rows)
{
    public static CanvasReadout ForSize(double widthPx, double heightPx, LengthUnits units) =>
        new([("W", units.Format(widthPx)), ("H", units.Format(heightPx))]);

    public static CanvasReadout ForOffset(double dxPx, double dyPx, LengthUnits units) =>
        new([("X", units.Format(dxPx)), ("Y", units.Format(dyPx))]);

    public static string FormatPercent(double percent, int decimals = 0) => Fixed(percent, decimals) + "%";

    public static string FormatDegrees(double degrees) => Fixed(degrees, 1) + "°";

    // Adding 0.0 turns a rounded -0 into 0, which "F" would otherwise print as "-0".
    internal static string Fixed(double value, int decimals) =>
        (Math.Round(value, decimals, MidpointRounding.AwayFromZero) + 0.0).ToString(
            "F" + decimals.ToString(CultureInfo.InvariantCulture),
            CultureInfo.InvariantCulture
        );
}

/// <summary>The ruler unit and the document's PPI, which together say how a length in document pixels reads.</summary>
public readonly record struct LengthUnits(RulerUnit Unit, double Ppi)
{
    public const double DefaultPpi = 72.0;

    public static LengthUnits Pixels { get; } = new(RulerUnit.Pixels, DefaultPpi);

    /// <summary>The units a tool's context reports, or pixels for a context with no such seam.</summary>
    public static LengthUnits Of(ToolContext? context) => context?.GetLengthUnits?.Invoke() ?? Pixels;

    public string Format(double documentPx)
    {
        if (Unit == RulerUnit.Pixels)
            return CanvasReadout.Fixed(documentPx, 0) + " px";
        double perUnit = RulerScale.DocumentPixelsPerUnit(Unit, Ppi > 0 ? Ppi : DefaultPpi);
        return CanvasReadout.Fixed(documentPx / perUnit, 2) + (Unit == RulerUnit.Inches ? " in" : " cm");
    }
}

/// <summary>
/// The readout plate: where it goes and how it is drawn. Coordinates are DIPs relative to the viewport's
/// origin, the space the canvas paints tool chrome in. Colours come from <see cref="EditorMetrics"/> because
/// the plate sits over the picture, not over the theme.
/// </summary>
internal static class ReadoutPlate
{
    internal const string Font = EditorMetrics.PlateFont;
    internal const float FontSize = EditorMetrics.ReadoutFontSize;
    internal const float LineHeight = EditorMetrics.ReadoutLineHeight;
    internal const float PadX = EditorMetrics.ReadoutPadX;
    internal const float PadY = EditorMetrics.ReadoutPadY;
    internal const float ColumnGap = EditorMetrics.ReadoutColumnGap;
    internal const float CursorGap = EditorMetrics.ReadoutCursorGap;
    internal const float Radius = EditorMetrics.ReadoutRadius;
    private const byte LabelAlpha = 170;

    /// <summary>
    /// Below and right of the cursor, flipped to the other side on an axis where it would leave the viewport,
    /// then held inside it. The gap is what keeps it from ever sitting under the cursor.
    /// </summary>
    public static PointD Place(PointD cursor, SizeD plate, SizeD viewport)
    {
        double x = cursor.X + CursorGap;
        if (x + plate.Width > viewport.Width)
            x = cursor.X - CursorGap - plate.Width;
        double y = cursor.Y + CursorGap;
        if (y + plate.Height > viewport.Height)
            y = cursor.Y - CursorGap - plate.Height;
        x = Math.Clamp(x, 0, Math.Max(0, viewport.Width - plate.Width));
        y = Math.Clamp(y, 0, Math.Max(0, viewport.Height - plate.Height));
        return new PointD(x, y);
    }

    /// <summary>Segoe UI's default figures are tabular, so values of equal length keep their width as they change.</summary>
    public static void Paint(IDrawingContext ctx, CanvasReadout readout, PointD cursor, SizeD viewport)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(readout);
        if (readout.Rows.IsDefaultOrEmpty)
            return;

        float labelWidth = 0;
        float valueWidth = 0;
        float rowHeight = LineHeight;
        foreach (var (label, value) in readout.Rows)
        {
            var (lw, lh) = ctx.MeasureText(label, Font, FontSize, 0);
            var (vw, vh) = ctx.MeasureText(value, Font, FontSize, 0);
            labelWidth = MathF.Max(labelWidth, lw);
            valueWidth = MathF.Max(valueWidth, vw);
            rowHeight = MathF.Max(rowHeight, MathF.Max(lh, vh));
        }

        float width = PadX * 2 + labelWidth + ColumnGap + valueWidth;
        float height = PadY * 2 + rowHeight * readout.Rows.Length;
        var origin = Place(cursor, new SizeD(width, height), viewport);
        float x = MathF.Round((float)origin.X);
        float y = MathF.Round((float)origin.Y);

        ctx.FillRoundedRect(x, y, width, height, Radius, EditorMetrics.ReadoutPlate);
        var labelInk = EditorMetrics.ReadoutText.WithAlpha(LabelAlpha);
        float rowY = y + PadY;
        foreach (var (label, value) in readout.Rows)
        {
            ctx.DrawText(label, Font, FontSize, 0, labelInk, x + PadX, rowY, labelWidth, rowHeight, hAlign: 0, vAlign: 1);
            ctx.DrawText(
                value,
                Font,
                FontSize,
                0,
                EditorMetrics.ReadoutText,
                x + PadX + labelWidth + ColumnGap,
                rowY,
                valueWidth,
                rowHeight,
                hAlign: 2,
                vAlign: 1
            );
            rowY += rowHeight;
        }
    }
}
