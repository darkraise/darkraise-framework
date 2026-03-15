using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Darkraise.WpfEx.Converters;

public class WindowOverlapVisibilityConverter : IMultiValueConverter
{
    public static readonly WindowOverlapVisibilityConverter Instance = new();

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values is [bool isOpen, bool applyBlurBackground] && isOpen && !applyBlurBackground)
        {
            return Visibility.Visible;
        }

        return Visibility.Collapsed;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotImplementedException();
}
