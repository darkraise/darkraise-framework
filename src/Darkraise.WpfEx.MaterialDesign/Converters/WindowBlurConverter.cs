using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media.Effects;

namespace Darkraise.WpfEx.Converters;

public class WindowBlurConverter : IMultiValueConverter
{
    public static readonly WindowBlurConverter Instance = new();

    public object? Convert(object?[]? values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values is [bool isOpen, bool applyBlurBackground, double blurRadius] && isOpen && applyBlurBackground)
        {
            return new BlurEffect() { Radius = blurRadius };
        }

        return null;
    }

    public object?[]? ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) =>
        throw new NotImplementedException();
}
