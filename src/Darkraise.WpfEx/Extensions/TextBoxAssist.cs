using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;

namespace Darkraise.WpfEx.Extensions;

/// <summary>
/// Attached properties for TextBox control enhancements.
/// </summary>
public class TextBoxAssist
{
    // Stores the TextChanged handler per TextBox instance so it can be unsubscribed.
    private static readonly ConditionalWeakTable<TextBox, TextChangedEventHandler> _scrollHandlers = new();

    /// <summary>
    /// Gets the AutoScrollToEnd attached property value.
    /// </summary>
    public static bool GetAutoScrollToEnd(DependencyObject obj)
    {
        return (bool)obj.GetValue(AutoScrollToEndProperty);
    }

    /// <summary>
    /// Sets the AutoScrollToEnd attached property value.
    /// </summary>
    public static void SetAutoScrollToEnd(DependencyObject obj, bool value)
    {
        obj.SetValue(AutoScrollToEndProperty, value);
    }

    /// <summary>
    /// Attached property that enables automatic scrolling to end on text change.
    /// </summary>
    public static readonly DependencyProperty AutoScrollToEndProperty = DependencyProperty.RegisterAttached(
        "AutoScrollToEnd",
        typeof(bool),
        typeof(TextBoxAssist),
        new PropertyMetadata(false, AutoScrollToEndPropertyChanged)
    );

    private static void AutoScrollToEndPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox textbox)
            return;

        if (e.NewValue is true)
        {
            TextChangedEventHandler handler = (s, _) => ((TextBox)s!).ScrollToEnd();
            _scrollHandlers.Add(textbox, handler);
            textbox.TextChanged += handler;
        }
        else
        {
            if (_scrollHandlers.TryGetValue(textbox, out var handler))
            {
                textbox.TextChanged -= handler;
                _scrollHandlers.Remove(textbox);
            }
        }
    }
}
