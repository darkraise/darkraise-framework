using System.Globalization;
using System.Windows.Data;

namespace Darkraise.WpfEx.Converters;

/// <summary>
/// Converts value equality to boolean (useful for radio buttons).
/// </summary>
public class EqualityToBooleanConverter : IValueConverter
{
    /// <inheritdoc />
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value?.Equals(parameter) ?? false;
    }

    /// <inheritdoc />
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value?.Equals(true) ?? false ? parameter : Binding.DoNothing;
    }
}
