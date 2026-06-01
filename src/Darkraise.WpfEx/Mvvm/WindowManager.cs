using System.Windows;
using System.Windows.Data;
using Darkraise.Mvvm;

namespace Darkraise.WpfEx;

/// <summary>
/// Default implementation of <see cref="IWindowManager"/> that uses
/// <see cref="ViewLocator"/> to create Views and host them in Windows.
/// </summary>
public class WindowManager : IWindowManager
{
    /// <inheritdoc />
    public virtual Task<bool?> ShowDialogAsync(object rootModel, IDictionary<string, object>? settings = null)
    {
        var window = CreateWindow(rootModel, isDialog: true, settings);
        return Task.FromResult(window.ShowDialog());
    }

    /// <inheritdoc />
    public virtual Task ShowWindowAsync(object rootModel, IDictionary<string, object>? settings = null)
    {
        var window = CreateWindow(rootModel, isDialog: false, settings);
        window.Show();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Creates a Window for the given ViewModel. Override in subclasses
    /// (e.g., DarkraiseWindowManager) to customize window creation.
    /// </summary>
    protected virtual Window CreateWindow(object rootModel, bool isDialog, IDictionary<string, object>? settings)
    {
        var view = ViewLocator.LocateForModel(rootModel);
        if (view is FrameworkElement fe)
            fe.DataContext = rootModel;

        Window window;
        if (view is Window w)
        {
            window = w;
        }
        else
        {
            window = new Window
            {
                Content = view,
                SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = isDialog ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            };

            // Apply the themed window style if available so dialogs
            // respect the current Light/Dark theme.
            if (Application.Current?.TryFindResource("Darkraise.Style.Window") is Style windowStyle)
                window.Style = windowStyle;
        }

        // Bind Window.Title to DisplayName
        if (rootModel is IScreen)
        {
            window.SetBinding(
                Window.TitleProperty,
                new Binding(nameof(IScreen.DisplayName)) { Source = rootModel, Mode = BindingMode.OneWay }
            );
        }

        // Wire TryCloseAsync → Window.Close and Window.Closed → DeactivateAsync
        if (rootModel is DarkraiseScreen screen)
        {
            screen.CloseAction = dialogResult =>
            {
                if (isDialog && dialogResult.HasValue)
                    window.DialogResult = dialogResult;
                else
                    window.Close();
            };

            window.Closed += (_, _) =>
                screen
                    .DeactivateAsync(close: true)
                    .ContinueWith(
                        t => System.Diagnostics.Debug.WriteLine($"DeactivateAsync failed: {t.Exception?.GetBaseException()}"),
                        System.Threading.CancellationToken.None,
                        System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted,
                        System.Threading.Tasks.TaskScheduler.Default
                    );
        }

        // Set owner for dialogs
        if (isDialog)
            window.Owner ??= InferOwner();

        ApplySettings(window, settings);

        return window;
    }

    private static Window? InferOwner()
    {
        var app = Application.Current;
        if (app?.MainWindow is null)
            return null;

        return app.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? app.MainWindow;
    }

    private static void ApplySettings(Window window, IDictionary<string, object>? settings)
    {
        if (settings is null)
            return;

        var windowType = typeof(Window);
        foreach (var (key, value) in settings)
        {
            var prop = windowType.GetProperty(key);
            if (prop is not null && prop.CanWrite)
                prop.SetValue(window, value);
        }
    }
}
