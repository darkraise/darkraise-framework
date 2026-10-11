using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Interop;

namespace Darkraise.Win32UI.Automation.Windows;

public readonly partial struct WindowHandle
{
    /// <summary>Gets the currently active foreground window.</summary>
    public static WindowHandle Active => new(NativeMethods.GetForegroundWindow());

    /// <summary>Gets the desktop window.</summary>
    public static WindowHandle Desktop => new(NativeMethods.GetDesktopWindow());

    /// <summary>
    /// Finds a top-level window by name and/or class name.
    /// Supports wildcard patterns (* and ?) in name and className.
    /// </summary>
    public static WindowHandle Find(
        string? name = null,
        string? className = null,
        string? programName = null,
        FindWindowOptions flags = FindWindowOptions.None,
        Func<WindowHandle, bool>? also = null
    )
    {
        var finder = new WindowFinder(name, className, programName, flags, also);
        return finder.Find();
    }

    /// <summary>
    /// Finds all top-level windows matching the criteria.
    /// </summary>
    public static WindowHandle[] FindAll(
        string? name = null,
        string? className = null,
        string? programName = null,
        FindWindowOptions flags = FindWindowOptions.None,
        Func<WindowHandle, bool>? also = null
    )
    {
        var finder = new WindowFinder(name, className, programName, flags, also);
        return finder.FindAll();
    }

    /// <summary>
    /// Fast window find using FindWindowEx API. Less flexible but faster.
    /// Does not support wildcards.
    /// </summary>
    public static WindowHandle FindFast(string? name = null, string? className = null) =>
        new(NativeMethods.FindWindowExW(0, 0, className, name));

    /// <summary>
    /// Finds a window or waits for it to appear.
    /// </summary>
    public static WindowHandle Wait(
        double timeoutSeconds,
        string? name = null,
        string? className = null,
        string? programName = null,
        FindWindowOptions flags = FindWindowOptions.None,
        Func<WindowHandle, bool>? also = null,
        CancellationToken cancellationToken = default
    )
    {
        var finder = new WindowFinder(name, className, programName, flags, also);
        return finder.Wait(timeoutSeconds, cancellationToken);
    }

    /// <summary>Gets all top-level windows.</summary>
    public static WindowHandle[] AllWindows
    {
        get
        {
            var list = new List<WindowHandle>();
            NativeMethods.EnumWindows(
                (hWnd, _) =>
                {
                    list.Add(new WindowHandle(hWnd));
                    return true;
                },
                0
            );
            return [.. list];
        }
    }

    /// <summary>Gets all visible top-level windows that would appear in the taskbar.</summary>
    public static WindowHandle[] MainWindows
    {
        get
        {
            var list = new List<WindowHandle>();
            NativeMethods.EnumWindows(
                (hWnd, _) =>
                {
                    var w = new WindowHandle(hWnd);
                    if (w.IsVisible && !w.Owner.IsAlive && w.IsTopLevel)
                        list.Add(w);
                    return true;
                },
                0
            );
            return [.. list];
        }
    }
}
