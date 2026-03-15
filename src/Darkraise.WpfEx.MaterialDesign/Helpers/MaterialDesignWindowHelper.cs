using System.Windows;
using System.Windows.Input;

namespace Darkraise.WpfEx;

/// <summary>
/// Helper for Material Design window commands.
/// </summary>
public static class MaterialDesignWindowHelper
{
    /// <summary>
    /// Close window command.
    /// </summary>
    public static readonly RoutedUICommand Close = new();

    /// <summary>
    /// Toggle maximize window command.
    /// </summary>
    public static readonly RoutedUICommand ToggleMaximize = new();

    /// <summary>
    /// Minimize window command.
    /// </summary>
    public static readonly RoutedUICommand Minimize = new();

    private static readonly CommandBinding CloseCommandBinding = new(Close, OnClose);
    private static readonly CommandBinding ToggleMaximizeCommandBinding = new(ToggleMaximize, OnToggleMaximize);
    private static readonly CommandBinding MinimizeCommandBinding = new(Minimize, OnMinimize);

    /// <summary>
    /// Registers window commands.
    /// </summary>
    public static void RegisterCommands(Window window)
    {
        window.CommandBindings.Add(CloseCommandBinding);
        if (window.ResizeMode != ResizeMode.NoResize)
        {
            window.CommandBindings.Add(ToggleMaximizeCommandBinding);
        }
        window.CommandBindings.Add(MinimizeCommandBinding);
    }

    /// <summary>
    /// Unregisters window commands.
    /// </summary>
    public static void UnregisterCommands(Window window)
    {
        window.CommandBindings.Remove(CloseCommandBinding);
        if (window.ResizeMode != ResizeMode.NoResize)
        {
            window.CommandBindings.Remove(ToggleMaximizeCommandBinding);
        }
        window.CommandBindings.Remove(MinimizeCommandBinding);
    }

    /// <summary>
    /// Handles the close command.
    /// </summary>
    public static void OnClose(object sender, ExecutedRoutedEventArgs e)
    {
        if (sender is Window window)
        {
            window.Close();
        }
    }

    /// <summary>
    /// Handles the toggle maximize command.
    /// </summary>
    public static void OnToggleMaximize(object sender, ExecutedRoutedEventArgs e)
    {
        if (sender is Window window)
        {
            window.WindowState = window.WindowState == WindowState.Normal ? WindowState.Maximized : WindowState.Normal;
        }
    }

    private static void OnMinimize(object sender, ExecutedRoutedEventArgs e)
    {
        if (sender is Window window)
        {
            window.WindowState = WindowState.Minimized;
        }
    }
}
