using Darkraise.Win32UI.Automation.Interop;

namespace Darkraise.Win32UI.Automation.Windows;

/// <summary>
/// Reusable window finder with wildcard/regex matching.
/// </summary>
public sealed class WindowFinder
{
    readonly string? _name;
    readonly string? _className;
    readonly string? _programName;
    readonly FindWindowOptions _flags;
    readonly Func<WindowHandle, bool>? _also;

    public WindowFinder(
        string? name = null,
        string? className = null,
        string? programName = null,
        FindWindowOptions flags = FindWindowOptions.None,
        Func<WindowHandle, bool>? also = null
    )
    {
        _name = name;
        _className = className;
        _programName = programName;
        _flags = flags;
        _also = also;
    }

    /// <summary>Finds the first matching window.</summary>
    public WindowHandle Find()
    {
        WindowHandle result = default;
        NativeMethods.EnumWindows(
            (hWnd, _) =>
            {
                var w = new WindowHandle(hWnd);
                if (Matches(w))
                {
                    result = w;
                    return false;
                }
                return true;
            },
            0
        );
        return result;
    }

    /// <summary>Finds all matching windows.</summary>
    public WindowHandle[] FindAll()
    {
        var list = new List<WindowHandle>();
        NativeMethods.EnumWindows(
            (hWnd, _) =>
            {
                var w = new WindowHandle(hWnd);
                if (Matches(w))
                    list.Add(w);
                return true;
            },
            0
        );
        return [.. list];
    }

    /// <summary>Checks if any matching window currently exists.</summary>
    public bool Exists() => !Find().IsNull;

    /// <summary>Finds a window or waits for it to appear.</summary>
    public WindowHandle Wait(double timeoutSeconds, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var found = Find();
        if (!found.IsNull)
            return found;

        var result = AutomationWait.WaitForValue<WindowHandle>(
            timeoutSeconds,
            () =>
            {
                var w = Find();
                return w.IsNull ? null : (WindowHandle?)w;
            },
            cancellationToken
        );

        return result
            ?? throw new TimeoutException(
                $"Window not found within {timeoutSeconds}s. Name={_name}, Class={_className}, Program={_programName}"
            );
    }

    bool Matches(WindowHandle w)
    {
        if ((_flags & FindWindowOptions.HiddenToo) == 0 && !w.IsVisible)
            return false;

        if (_name is not null && !WildcardMatcher.IsMatch(w.Name, _name, _flags))
            return false;

        if (_className is not null && !WildcardMatcher.IsMatch(w.ClassName, _className, _flags))
            return false;

        if (_programName is not null && !WildcardMatcher.IsMatch(w.ProgramName, _programName, _flags))
            return false;

        if (_also is not null && !_also(w))
            return false;

        return true;
    }
}
