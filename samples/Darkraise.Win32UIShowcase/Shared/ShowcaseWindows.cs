namespace Darkraise.Win32UIShowcase.Shared;

using System.Runtime.ExceptionServices;
using Darkraise.DependencyInjection;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;

/// <summary>
/// Optional seam for MVVM apps opened through <see cref="ShowcaseWindows.OpenScreen{TVm}"/>:
/// implemented by a view — or by the ViewModel itself when the view is framework-owned
/// (an <c>AppShellViewModel</c> hosted in the shared <c>AppShellView</c>) — that needs the
/// hosting <see cref="Window"/> after it is shown: window-scoped hotkeys
/// (<see cref="FocusHotkey"/>), context menus, modal dialog hosting, etc.
/// </summary>
public interface IWindowAware
{
    void OnWindowReady(Window window);
}

/// <summary>
/// Window bootstrap helper (shared doc §1.4/§2.2). Both hosting idioms flow through here:
/// <see cref="OpenScreen{TVm}"/> resolves a ViewModel, locates its view, and hosts it in a
/// configured <see cref="Window"/>; <see cref="Open"/> takes a view-first window factory.
/// Re-launching an already-open app activates its window instead of duplicating it.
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
        var (root, view) = DataTemplateBinder.CreateViewWithInstance(vm);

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

    public static Window Open(string key, Func<Window> factory, AppIcon? icon = null)
    {
        if (TryActivate(key) is { } existing)
            return existing;

        var window = factory();
        if (window.Handle == IntPtr.Zero)
            window.Show();
        window.SetAppIcon(icon);
        _open[key] = window;
        return window;
    }

    /// <summary>The live window for a key, or null when it is not open. Used by the capture harness.</summary>
    public static Window? Get(string key) =>
        _open.TryGetValue(key, out var window) && window.Handle != IntPtr.Zero ? window : null;

    /// <summary>Close every tracked app window (capture harness teardown).</summary>
    public static void CloseAll()
    {
        foreach (var window in _open.Values.ToArray())
            if (window.Handle != IntPtr.Zero)
                window.Close();
        _open.Clear();
    }

    private static Window? TryActivate(string key)
    {
        if (!_open.TryGetValue(key, out var window))
            return null;
        if (window.Handle == IntPtr.Zero)
        {
            // The window was closed since — its HWND is gone. Drop the stale entry and reopen.
            _open.Remove(key);
            return null;
        }
        window.Activate();
        return window;
    }

    // Route a fire-and-forget activation failure to the UI thread's dispatch-exception
    // boundary instead of silently discarding it (mirrors ApplicationBootstrapper).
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
