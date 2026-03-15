using System.Windows;

namespace Darkraise.WpfEx.Converters;

/// <summary>
/// Converts boolean to visibility with inverse logic (true = Collapsed, false = Visible).
/// </summary>
public class InverseBooleanToVisibilityConverter : BooleanConverterBase<Visibility>
{
    /// <summary>
    /// Creates a new InverseBooleanToVisibilityConverter.
    /// </summary>
    public InverseBooleanToVisibilityConverter()
        : base(Visibility.Collapsed, Visibility.Visible) { }
}
