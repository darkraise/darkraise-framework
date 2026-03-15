using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Darkraise.WpfEx.Converters;

/// <summary>
/// Converts null/non-null values to visibility.
/// </summary>
public class NullableToVisibilityConverter : IValueConverter
{
    /// <summary>
    /// Gets or sets the visibility to return when the value is null.
    /// </summary>
    public Visibility NullValue { get; set; } = Visibility.Collapsed;

    /// <summary>
    /// Gets or sets the visibility to return when the value is not null.
    /// </summary>
    public Visibility NotNullValue { get; set; }

    /// <inheritdoc />
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value == null ? NullValue : NotNullValue;
    }

    /// <inheritdoc />
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return Binding.DoNothing;
    }
}
