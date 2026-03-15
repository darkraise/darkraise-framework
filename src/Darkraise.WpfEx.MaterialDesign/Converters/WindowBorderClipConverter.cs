using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace Darkraise.WpfEx.Converters;

public class WindowBorderClipConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (
            values.Length < 4
            || !double.TryParse(values[0].ToString(), out double width)
            || !double.TryParse(values[1].ToString(), out double height)
            || !(values[2] is CornerRadius cornerRadius)
            || !(values[3] is Thickness borderThickness)
        )
        {
            return DependencyProperty.UnsetValue;
        }

        if (width < 1 || height < 1)
        {
            return DependencyProperty.UnsetValue;
        }

        // Calculate the inner rectangle dimensions
        double left = 0;
        double top = 0;
        double right = width - borderThickness.Right * 2;
        double bottom = height - borderThickness.Bottom * 2;

        // Ensure we have valid dimensions
        if (right <= left || bottom <= top)
        {
            return DependencyProperty.UnsetValue;
        }

        // Calculate the corner radii, accounting for border thickness
        double topLeftRadius = Math.Max(0, cornerRadius.TopLeft - borderThickness.Left);
        double topRightRadius = Math.Max(0, cornerRadius.TopRight - borderThickness.Right);
        double bottomRightRadius = Math.Max(0, cornerRadius.BottomRight - borderThickness.Right);
        double bottomLeftRadius = Math.Max(0, cornerRadius.BottomLeft - borderThickness.Left);

        // Create the geometry
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            // Start at top left
            context.BeginFigure(new Point(left + topLeftRadius, top), true, true);

            // Top edge and top-right corner
            context.LineTo(new Point(right - topRightRadius, top), true, true);
            if (topRightRadius > 0)
            {
                context.ArcTo(
                    new Point(right, top + topRightRadius),
                    new Size(topRightRadius, topRightRadius),
                    90,
                    false,
                    SweepDirection.Clockwise,
                    true,
                    true
                );
            }

            // Right edge and bottom-right corner
            context.LineTo(new Point(right, bottom - bottomRightRadius), true, true);
            if (bottomRightRadius > 0)
            {
                context.ArcTo(
                    new Point(right - bottomRightRadius, bottom),
                    new Size(bottomRightRadius, bottomRightRadius),
                    90,
                    false,
                    SweepDirection.Clockwise,
                    true,
                    true
                );
            }

            // Bottom edge and bottom-left corner
            context.LineTo(new Point(left + bottomLeftRadius, bottom), true, true);
            if (bottomLeftRadius > 0)
            {
                context.ArcTo(
                    new Point(left, bottom - bottomLeftRadius),
                    new Size(bottomLeftRadius, bottomLeftRadius),
                    90,
                    false,
                    SweepDirection.Clockwise,
                    true,
                    true
                );
            }

            // Left edge and top-left corner
            context.LineTo(new Point(left, top + topLeftRadius), true, true);
            if (topLeftRadius > 0)
            {
                context.ArcTo(
                    new Point(left + topLeftRadius, top),
                    new Size(topLeftRadius, topLeftRadius),
                    90,
                    false,
                    SweepDirection.Clockwise,
                    true,
                    true
                );
            }
        }

        // Freeze the geometry for better performance
        geometry.Freeze();
        return geometry;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}
