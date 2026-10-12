namespace Darkraise.Win32UIDramlShowcase.Shared;

using System.Runtime.ExceptionServices;
using Darkraise.DependencyInjection;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UIShowcase.Shared;

/// <summary>
/// Window bootstrap helper (adapted from the fluent showcase): <see cref="OpenScreen{TVm}"/>
/// resolves a ViewModel, locates its shim view via the ViewLocator convention, and hosts it in a
/// configured <see cref="Window"/>. Re-launching an already-open screen activates its window
/// instead of duplicating it.
/// </summary>
public static class ShowcaseWindows
{
    private static readonly Dictionary<string, Window> _open = [];

    public static Window OpenScreen<TVm>(
        IServiceResolver resolver,
        string key,
        string title,
        Size size,
        Size min,
        AppIcon? icon = null
    )
        where TVm : DarkraiseScreen
    {
        if (TryActivate(key) is { } existing)
            return existing;

        var vm = resolver.GetRequiredService<TVm>();
        if (vm.DisplayName.Length == 0)
            vm.DisplayName = title;

        var window = new Window
        {
            Title = title,
            Width = size.Width,
            Height = size.Height,
            MinWidth = min.Width,
            MinHeight = min.Height,
        };
        var (root, view) = DataTemplateBinder.CreateRegisteredViewWithInstance(vm);

        // Mirror ApplicationBootstrapper.ShowRootView: a view opts into custom chrome by
        // implementing ITitleBarProvider — chrome first so the title bar reads active colors.
        if (view is ITitleBarProvider provider)
        {
            provider.ConfigureChrome(window.Chrome);
            window.TitleBar = provider.CreateTitleBar();
            if (string.IsNullOrEmpty(window.TitleBar.Title) && window.Title.Length > 0)
                window.TitleBar.Title = window.Title;
        }

        if (root is not null)
            window.Add(root);

        window.Show();
        window.SetAppIcon(icon);
        vm.CloseAction = _ => window.Close();
        if (view is IWindowAware aware)
            aware.OnWindowReady(window);
        if (vm is IWindowAware vmAware)
            vmAware.OnWindowReady(window);
        ObserveActivation(vm.ActivateAsync());
        _open[key] = window;
        return window;
    }

    private static Window? TryActivate(string key)
    {
        if (!_open.TryGetValue(key, out var window))
            return null;
        if (window.Handle == IntPtr.Zero)
        {
            _open.Remove(key);
            return null;
        }
        window.Activate();
        return window;
    }

    // Route a fire-and-forget activation failure to the UI thread's dispatch-exception boundary
    // instead of silently discarding it (mirrors ApplicationBootstrapper).
    private static void ObserveActivation(Task activation) =>
        activation.ContinueWith(
            t =>
            {
                if (t.Exception?.GetBaseException() is { } ex)
                    MessageLoop.BeginInvoke(() => ExceptionDispatchInfo.Capture(ex).Throw());
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
}
