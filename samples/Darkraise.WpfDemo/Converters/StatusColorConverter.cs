using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace Darkraise.WpfDemo.Converters;

public class StatusColorConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is true
            ? new SolidColorBrush(Color.FromRgb(76, 175, 80))  // Green
            : new SolidColorBrush(Color.FromRgb(158, 158, 158)); // Grey
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}
