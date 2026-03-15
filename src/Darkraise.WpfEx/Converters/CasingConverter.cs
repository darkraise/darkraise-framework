using System.Globalization;
using System.Windows.Controls;
using System.Windows.Data;

namespace Darkraise.WpfEx.Converters;

/// <summary>
/// Converts string values to upper or lower case.
/// </summary>
public class CasingConverter : IValueConverter
{
    /// <inheritdoc />
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is string strValue && parameter is CharacterCasing casing
            ? casing switch
            {
                CharacterCasing.Normal => strValue,
                CharacterCasing.Upper => strValue.ToUpper(),
                CharacterCasing.Lower => strValue.ToLower(),
                _ => Binding.DoNothing,
            }
            : Binding.DoNothing;
    }

    /// <inheritdoc />
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return Binding.DoNothing;
    }
}
