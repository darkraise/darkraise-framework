using System.Windows;
using System.Windows.Input;

namespace Darkraise.WpfEx.Theming;

/// <summary>
/// Attached property that registers <see cref="SystemCommands"/> command bindings
/// on a <see cref="Window"/> so that the custom-chrome caption buttons work.
/// </summary>
public static class WindowChromeHelper
{
    public static readonly DependencyProperty EnableCaptionCommandsProperty =
        DependencyProperty.RegisterAttached(
            "EnableCaptionCommands",
            typeof(bool),
            typeof(WindowChromeHelper),
            new PropertyMetadata(false, OnEnableCaptionCommandsChanged));

    public static void SetEnableCaptionCommands(DependencyObject element, bool value) =>
        element.SetValue(EnableCaptionCommandsProperty, value);

    public static bool GetEnableCaptionCommands(DependencyObject element) =>
        (bool)element.GetValue(EnableCaptionCommandsProperty);

    private static void OnEnableCaptionCommandsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Window window || e.NewValue is not true)
            return;

        window.CommandBindings.Add(new CommandBinding(
            SystemCommands.MinimizeWindowCommand,
            (s, _) => SystemCommands.MinimizeWindow((Window)s)));

        window.CommandBindings.Add(new CommandBinding(
            SystemCommands.MaximizeWindowCommand,
            (s, _) => SystemCommands.MaximizeWindow((Window)s)));

        window.CommandBindings.Add(new CommandBinding(
            SystemCommands.RestoreWindowCommand,
            (s, _) => SystemCommands.RestoreWindow((Window)s)));

        window.CommandBindings.Add(new CommandBinding(
            SystemCommands.CloseWindowCommand,
            (s, _) => SystemCommands.CloseWindow((Window)s)));
    }
}
