using System.Windows;
using System.Windows.Markup;

namespace Darkraise.WpfEx.Markup;

/// <summary>
/// Resource dictionary that loads the default Material Design styles.
/// </summary>
[Localizability(LocalizationCategory.Ignore)]
[Ambient]
[UsableDuringInitialization(true)]
public class DefaultControlsDictionary : ResourceDictionary
{
    /// <summary>
    /// Creates a new DefaultControlsDictionary.
    /// </summary>
    public DefaultControlsDictionary()
    {
        Source = new Uri(
            $"pack://application:,,,/Darkraise.WpfEx.MaterialDesign;component/Styles/Defaults.xaml",
            UriKind.Absolute
        );
    }
}
