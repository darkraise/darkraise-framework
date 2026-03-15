using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Caliburn.Micro;
using Darkraise.WpfEx.Extensions;

namespace Darkraise.WpfEx;

/// <summary>
/// Attached properties for customizing TabControl appearance.
/// </summary>
public static class TabControlAssist
{
    /// <summary>
    /// The alignment of the horizontal tab headers in the TabControl.
    /// </summary>
    public static readonly DependencyProperty TabHeaderHorizontalAlignmentProperty =
        DependencyProperty.RegisterAttached(
            "TabHeaderHorizontalAlignment",
            typeof(HorizontalAlignment),
            typeof(TabControlAssist),
            new FrameworkPropertyMetadata(HorizontalAlignment.Left, FrameworkPropertyMetadataOptions.Inherits, null)
        );

    /// <summary>
    /// Gets the alignment of the horizontal tab headers.
    /// </summary>
    public static HorizontalAlignment GetTabHeaderHorizontalAlignment(DependencyObject element)
    {
        return (HorizontalAlignment)element.GetValue(TabHeaderHorizontalAlignmentProperty);
    }

    /// <summary>
    /// Sets the alignment of the horizontal tab headers.
    /// </summary>
    public static void SetTabHeaderHorizontalAlignment(DependencyObject element, HorizontalAlignment value)
    {
        element.SetValue(TabHeaderHorizontalAlignmentProperty, value);
    }

    /// <summary>
    /// The alignment of the vertical tab headers in the TabControl.
    /// </summary>
    public static readonly DependencyProperty TabHeaderVerticalAlignmentProperty = DependencyProperty.RegisterAttached(
        "TabHeaderVerticalAlignment",
        typeof(VerticalAlignment),
        typeof(TabControlAssist),
        new FrameworkPropertyMetadata(VerticalAlignment.Top, FrameworkPropertyMetadataOptions.Inherits, null)
    );

    /// <summary>
    /// Gets the alignment of the vertical tab headers.
    /// </summary>
    public static VerticalAlignment GetTabHeaderVerticalAlignment(DependencyObject element)
    {
        return (VerticalAlignment)element.GetValue(TabHeaderVerticalAlignmentProperty);
    }

    /// <summary>
    /// Sets the alignment of the vertical tab headers.
    /// </summary>
    public static void SetTabHeaderVerticalAlignment(DependencyObject element, VerticalAlignment value)
    {
        element.SetValue(TabHeaderVerticalAlignmentProperty, value);
    }

    /// <summary>
    /// The brush for not selected tab headers.
    /// </summary>
    public static readonly DependencyProperty TabHeaderInactiveBrushProperty = DependencyProperty.RegisterAttached(
        "TabHeaderInactiveBrush",
        typeof(Brush),
        typeof(TabControlAssist),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits, null)
    );

    /// <summary>
    /// Gets the brush for not selected tab headers.
    /// </summary>
    public static Brush GetTabHeaderInactiveBrush(DependencyObject element)
    {
        return (Brush)element.GetValue(TabHeaderInactiveBrushProperty);
    }

    /// <summary>
    /// Sets the brush for not selected tab headers.
    /// </summary>
    public static void SetTabHeaderInactiveBrush(DependencyObject element, Brush value)
    {
        element.SetValue(TabHeaderInactiveBrushProperty, value);
    }

    /// <summary>
    /// The opacity for not selected tab headers.
    /// </summary>
    public static readonly DependencyProperty TabHeaderInactiveOpacityProperty = DependencyProperty.RegisterAttached(
        "TabHeaderInactiveOpacity",
        typeof(double),
        typeof(TabControlAssist),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.Inherits, null)
    );

    /// <summary>
    /// Gets the opacity for not selected tab headers.
    /// </summary>
    public static double GetTabHeaderInactiveOpacity(DependencyObject element)
    {
        return (double)element.GetValue(TabHeaderInactiveOpacityProperty);
    }

    /// <summary>
    /// Sets the opacity for not selected tab headers.
    /// </summary>
    public static void SetTabHeaderInactiveOpacity(DependencyObject element, double value)
    {
        element.SetValue(TabHeaderInactiveOpacityProperty, value);
    }

    /// <summary>
    /// The highlight color of the selected tab item header.
    /// </summary>
    public static readonly DependencyProperty TabHeaderHighlightBrushProperty = DependencyProperty.RegisterAttached(
        "TabHeaderHighlightBrush",
        typeof(Brush),
        typeof(TabControlAssist),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits, null)
    );

    /// <summary>
    /// Gets the highlight color of the selected tab item header.
    /// </summary>
    public static Brush GetTabHeaderHighlightBrush(DependencyObject element)
    {
        return (Brush)element.GetValue(TabHeaderHighlightBrushProperty);
    }

    /// <summary>
    /// Sets the highlight color of the selected tab item header.
    /// </summary>
    public static void SetTabHeaderHighlightBrush(DependencyObject element, Brush value)
    {
        element.SetValue(TabHeaderHighlightBrushProperty, value);
    }

    /// <summary>
    /// The current color of the tab item header.
    /// </summary>
    public static readonly DependencyProperty TabHeaderForegroundProperty = DependencyProperty.RegisterAttached(
        "TabHeaderForeground",
        typeof(Brush),
        typeof(TabControlAssist),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits, null)
    );

    /// <summary>
    /// Gets the current color of the tab item header.
    /// </summary>
    public static Brush GetTabHeaderForeground(DependencyObject element)
    {
        return (Brush)element.GetValue(TabHeaderForegroundProperty);
    }

    /// <summary>
    /// Sets the current color of the tab item header.
    /// </summary>
    public static void SetTabHeaderForeground(DependencyObject element, Brush value)
    {
        element.SetValue(TabHeaderForegroundProperty, value);
    }

    /// <summary>
    /// The current font size of the tab item header.
    /// </summary>
    public static readonly DependencyProperty TabHeaderFontSizeProperty = DependencyProperty.RegisterAttached(
        "TabHeaderFontSize",
        typeof(double),
        typeof(TabControlAssist),
        new FrameworkPropertyMetadata(14.0, FrameworkPropertyMetadataOptions.Inherits, null)
    );

    /// <summary>
    /// Gets the current font size of the tab item header.
    /// </summary>
    public static double GetTabHeaderFontSize(DependencyObject element)
    {
        return (double)element.GetValue(TabHeaderFontSizeProperty);
    }

    /// <summary>
    /// Sets the current font size of the tab item header.
    /// </summary>
    public static void SetTabHeaderFontSize(DependencyObject element, double value)
    {
        element.SetValue(TabHeaderFontSizeProperty, value);
    }

    /// <summary>
    /// The current font weight of the tab item header.
    /// </summary>
    public static readonly DependencyProperty TabHeaderFontWeightProperty = DependencyProperty.RegisterAttached(
        "TabHeaderFontWeight",
        typeof(FontWeight),
        typeof(TabControlAssist),
        new FrameworkPropertyMetadata(FontWeights.Medium, FrameworkPropertyMetadataOptions.Inherits, null)
    );

    /// <summary>
    /// Gets the current font weight of the tab item header.
    /// </summary>
    public static FontWeight GetTabHeaderFontWeight(DependencyObject element)
    {
        return (FontWeight)element.GetValue(TabHeaderFontWeightProperty);
    }

    /// <summary>
    /// Sets the current font weight of the tab item header.
    /// </summary>
    public static void SetTabHeaderFontWeight(DependencyObject element, FontWeight value)
    {
        element.SetValue(TabHeaderFontWeightProperty, value);
    }

    /// <summary>
    /// The current margin of the tab item header's content.
    /// </summary>
    public static readonly DependencyProperty TabHeaderMarginProperty = DependencyProperty.RegisterAttached(
        "TabHeaderMargin",
        typeof(Thickness),
        typeof(TabControlAssist),
        new FrameworkPropertyMetadata(new Thickness(24, 12, 24, 12), FrameworkPropertyMetadataOptions.Inherits, null)
    );

    /// <summary>
    /// Gets the current margin of the tab item header's content.
    /// </summary>
    public static Thickness GetTabHeaderMargin(DependencyObject element)
    {
        return (Thickness)element.GetValue(TabHeaderMarginProperty);
    }

    /// <summary>
    /// Sets the current margin of the tab item header's content.
    /// </summary>
    public static void SetTabHeaderMargin(DependencyObject element, Thickness value)
    {
        element.SetValue(TabHeaderMarginProperty, value);
    }

    /// <summary>
    /// The minimum width of the tab header.
    /// </summary>
    public static readonly DependencyProperty TabHeaderMinWidthProperty = DependencyProperty.RegisterAttached(
        "TabHeaderMinWidth",
        typeof(double),
        typeof(TabControlAssist),
        new FrameworkPropertyMetadata(96d, FrameworkPropertyMetadataOptions.Inherits, null)
    );

    /// <summary>
    /// Gets the minimum width of the tab header.
    /// </summary>
    public static double GetTabHeaderMinWidth(DependencyObject element)
    {
        return (double)element.GetValue(TabHeaderMinWidthProperty);
    }

    /// <summary>
    /// Sets the minimum width of the tab header.
    /// </summary>
    public static void SetTabHeaderMinWidth(DependencyObject element, double value)
    {
        element.SetValue(TabHeaderMinWidthProperty, value);
    }

    /// <summary>
    /// The minimum height of the tab header.
    /// </summary>
    public static readonly DependencyProperty TabHeaderMinHeightProperty = DependencyProperty.RegisterAttached(
        "TabHeaderMinHeight",
        typeof(double),
        typeof(TabControlAssist),
        new FrameworkPropertyMetadata(40d, FrameworkPropertyMetadataOptions.Inherits, null)
    );

    /// <summary>
    /// Gets the minimum height of the tab header.
    /// </summary>
    public static double GetTabHeaderMinHeight(DependencyObject element)
    {
        return (double)element.GetValue(TabHeaderMinHeightProperty);
    }

    /// <summary>
    /// Sets the minimum height of the tab header.
    /// </summary>
    public static void SetTabHeaderMinHeight(DependencyObject element, double value)
    {
        element.SetValue(TabHeaderMinHeightProperty, value);
    }

    /// <summary>
    /// The height of the selected indicator.
    /// </summary>
    public static readonly DependencyProperty SelectedIndicatorHeightProperty = DependencyProperty.RegisterAttached(
        "SelectedIndicatorHeight",
        typeof(double),
        typeof(TabControlAssist),
        new FrameworkPropertyMetadata(6d, FrameworkPropertyMetadataOptions.Inherits, null)
    );

    /// <summary>
    /// Gets the height of the selected indicator.
    /// </summary>
    public static double GetSelectedIndicatorHeight(DependencyObject element)
    {
        return (double)element.GetValue(SelectedIndicatorHeightProperty);
    }

    /// <summary>
    /// Sets the height of the selected indicator.
    /// </summary>
    public static void SetSelectedIndicatorHeight(DependencyObject element, double value)
    {
        element.SetValue(SelectedIndicatorHeightProperty, value);
    }

    /// <summary>
    /// Whether to show the close button.
    /// </summary>
    public static readonly DependencyProperty ShowCloseButtonProperty = DependencyProperty.RegisterAttached(
        "ShowCloseButton",
        typeof(bool),
        typeof(TabControlAssist),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits, null)
    );

    /// <summary>
    /// Gets whether to show the close button.
    /// </summary>
    public static bool GetShowCloseButton(DependencyObject element)
    {
        return (bool)element.GetValue(ShowCloseButtonProperty);
    }

    /// <summary>
    /// Sets whether to show the close button.
    /// </summary>
    public static void SetShowCloseButton(DependencyObject element, bool value)
    {
        element.SetValue(ShowCloseButtonProperty, value);
    }

    /// <summary>
    /// Command to close a tab.
    /// </summary>
    public static readonly RoutedCommand CloseTabCommand = new();

    static TabControlAssist()
    {
        CommandManager.RegisterClassCommandBinding(
            typeof(TabControl),
            new CommandBinding(CloseTabCommand, CloseTabHandler)
        );
    }

    private static void CloseTabHandler(object sender, ExecutedRoutedEventArgs executedRoutedEventArgs)
    {
        if (executedRoutedEventArgs.Handled)
        {
            return;
        }

        executedRoutedEventArgs.Handled = true;
        var tabControl = (TabControl)executedRoutedEventArgs.Source;
        var closeButton = (Button)executedRoutedEventArgs.OriginalSource;
        var tabItem = closeButton.FindParent<TabItem>();
        var conductor = (IConductor)tabControl.DataContext;
        if (tabItem != null && conductor != null)
        {
            conductor.DeactivateItemAsync(tabItem.DataContext, true);
        }
    }
}
