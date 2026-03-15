using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Darkraise.WpfEx.Converters;

/// <summary>
/// Converts page count to visibility (visible if more than 1 page).
/// </summary>
public class TotalPageToVisibilityConverter : IValueConverter
{
    /// <inheritdoc />
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return int.TryParse(value?.ToString(), out var page) && page > 1
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    /// <inheritdoc />
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return Binding.DoNothing;
    }
}
