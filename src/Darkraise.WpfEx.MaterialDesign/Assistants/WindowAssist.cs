using System.Linq;
using System.Windows;
using Darkraise.WpfEx.MaterialDesign.Behaviors;
using Microsoft.Xaml.Behaviors;

namespace Darkraise.WpfEx;

public static class WindowAssist
{
    public static readonly DependencyProperty ShowMinimizeButtonProperty = DependencyProperty.RegisterAttached(
        "ShowMinimizeButton",
        typeof(bool),
        typeof(WindowAssist),
        new PropertyMetadata(true)
    );

    public static void SetShowMinimizeButton(DependencyObject element, bool value)
    {
        element.SetValue(ShowMinimizeButtonProperty, value);
    }

    public static bool GetShowMinimizeButton(DependencyObject element)
    {
        return (bool)element.GetValue(ShowMinimizeButtonProperty);
    }

    public static readonly DependencyProperty ShowMaximizeButtonProperty = DependencyProperty.RegisterAttached(
        "ShowMaximizeButton",
        typeof(bool),
        typeof(WindowAssist),
        new PropertyMetadata(true)
    );

    public static void SetShowMaximizeButton(DependencyObject element, bool value)
    {
        element.SetValue(ShowMaximizeButtonProperty, value);
    }

    public static bool GetShowMaximizeButton(DependencyObject element)
    {
        return (bool)element.GetValue(ShowMaximizeButtonProperty);
    }

    public static readonly DependencyProperty HeaderContentProperty = DependencyProperty.RegisterAttached(
        "HeaderContent",
        typeof(object),
        typeof(WindowAssist),
        new PropertyMetadata(default(object))
    );

    public static void SetHeaderContent(DependencyObject element, object value)
    {
        element.SetValue(HeaderContentProperty, value);
    }

    public static object GetHeaderContent(DependencyObject element)
    {
        return element.GetValue(HeaderContentProperty);
    }

    public static readonly DependencyProperty CustomButtonContentProperty = DependencyProperty.RegisterAttached(
        "CustomButtonContent",
        typeof(object),
        typeof(WindowAssist),
        new PropertyMetadata(default(object))
    );

    public static void SetCustomButtonContent(DependencyObject element, object value)
    {
        element.SetValue(CustomButtonContentProperty, value);
    }

    public static object GetCustomButtonContent(DependencyObject element)
    {
        return element.GetValue(CustomButtonContentProperty);
    }

    public static readonly DependencyProperty EnableMaximizeBehaviorProperty = DependencyProperty.RegisterAttached(
        "EnableMaximizeBehavior",
        typeof(bool),
        typeof(WindowAssist),
        new PropertyMetadata(false, OnEnableMaximizeChanged)
    );

    public static bool GetEnableMaximizeBehavior(Window window)
    {
        return (bool)window.GetValue(EnableMaximizeBehaviorProperty);
    }

    public static void SetEnableMaximizeBehavior(Window window, bool value)
    {
        window.SetValue(EnableMaximizeBehaviorProperty, value);
    }

    private static void OnEnableMaximizeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Window window)
        {
            var behaviors = Interaction.GetBehaviors(window);
            var existingBehavior = behaviors.FirstOrDefault(b => b is WindowMaximizeBehavior);

            if ((bool)e.NewValue)
            {
                if (existingBehavior == null)
                {
                    behaviors.Add(new WindowMaximizeBehavior());
                }
            }
            else
            {
                if (existingBehavior != null)
                {
                    behaviors.Remove(existingBehavior);
                }
            }
        }
    }

    public static readonly DependencyProperty IsToolWindowProperty = DependencyProperty.RegisterAttached(
        "IsToolWindow",
        typeof(bool),
        typeof(WindowAssist),
        new PropertyMetadata(false)
    );

    public static bool GetIsToolWindow(Window window)
    {
        return (bool)window.GetValue(IsToolWindowProperty);
    }

    public static void SetIsToolWindow(Window window, bool value)
    {
        window.SetValue(IsToolWindowProperty, value);
    }

    public static readonly DependencyProperty IsOverlayOpenedProperty = DependencyProperty.RegisterAttached(
        "IsOverlayOpened",
        typeof(bool),
        typeof(WindowAssist),
        new PropertyMetadata(false)
    );

    public static bool GetIsOverlayOpened(Window window)
    {
        return (bool)window.GetValue(IsOverlayOpenedProperty);
    }

    public static void SetIsOverlayOpened(Window window, bool value)
    {
        window.SetValue(IsOverlayOpenedProperty, value);
    }

    public static readonly DependencyProperty ApplyBlurOverlayProperty = DependencyProperty.RegisterAttached(
        "ApplyBlurOverlay",
        typeof(bool),
        typeof(WindowAssist),
        new PropertyMetadata(false)
    );

    public static bool GetApplyBlurOverlay(Window window)
    {
        return (bool)window.GetValue(ApplyBlurOverlayProperty);
    }

    public static void SetApplyBlurOverlay(Window window, bool value)
    {
        window.SetValue(ApplyBlurOverlayProperty, value);
    }

    public static readonly DependencyProperty BlurRadiusProperty = DependencyProperty.RegisterAttached(
        "BlurRadius",
        typeof(double),
        typeof(WindowAssist),
        new PropertyMetadata(8.0d)
    );

    public static double GetBlurRadius(Window window)
    {
        return (double)window.GetValue(BlurRadiusProperty);
    }

    public static void SetBlurRadius(Window window, double value)
    {
        window.SetValue(BlurRadiusProperty, value);
    }

    public static readonly DependencyProperty TitleBarHeightProperty = DependencyProperty.RegisterAttached(
        "TitleBarHeight",
        typeof(double),
        typeof(WindowAssist),
        new PropertyMetadata(46.0d)
    );

    public static double GetTitleBarHeight(Window window)
    {
        return (double)window.GetValue(TitleBarHeightProperty);
    }

    public static void SetTitleBarHeight(Window window, double value)
    {
        window.SetValue(TitleBarHeightProperty, value);
    }

    public static readonly DependencyProperty HideDialogOwnerProperty = DependencyProperty.RegisterAttached(
        "HideDialogOwner",
        typeof(bool),
        typeof(WindowAssist),
        new PropertyMetadata(false)
    );

    public static bool GetHideDialogOwner(Window window)
    {
        return (bool)window.GetValue(HideDialogOwnerProperty);
    }

    public static void SetHideDialogOwner(Window window, bool value)
    {
        window.SetValue(HideDialogOwnerProperty, value);
    }
}
