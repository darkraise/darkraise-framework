using System.Globalization;
using System.Windows.Data;

namespace Darkraise.AutomationHelper.Converters;

public class NavIconConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value?.ToString() switch
        {
            "Find Window" => "WindowRestore",
            "Find UI Element" => "SelectionSearch",
            "Find Image" => "ImageSearch",
            "Screen Capture" => "MonitorScreenshot",
            "Color Picker" => "Eyedropper",
            "Input Recorder" => "RecordCircle",
            _ => "CircleOutline",
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}
