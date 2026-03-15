using System.Globalization;
using System.Windows.Data;

namespace Darkraise.WpfDemo.Converters;

public class NavIconConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value?.ToString() switch
        {
            "Controls" => "Widgets",
            "Commands" => "GestureTap",
            "Form" => "FormTextbox",
            "DataGrid" => "Table",
            "DI & CQRS" => "CubeOutline",
            "Logging" => "TextBoxOutline",
            "HTML & XPath" => "CodeTags",
            "Text Tools" => "FileDocumentOutline",
            "Network" => "Lan",
            "Git" => "Git",
            "Strings" => "FormatText",
            "Utilities" => "Wrench",
            "Automation" => "Robot",
            "System Info" => "Monitor",
            "Sound & Media" => "VolumeHigh",
            "Dialogs & Menus" => "MessageOutline",
            "File Tools" => "FolderOutline",
            _ => "CircleOutline"
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}
