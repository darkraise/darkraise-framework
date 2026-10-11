using Darkraise.Win32UI.Automation.Interop;

namespace Darkraise.Win32UI.Automation.Windows;

/// <summary>
/// Reusable child window/control finder.
/// </summary>
public sealed class ChildWindowFinder
{
    readonly nint _parent;
    readonly string? _name;
    readonly string? _className;
    readonly int? _controlId;
    readonly FindWindowOptions _flags;
    readonly Func<WindowHandle, bool>? _also;

    public ChildWindowFinder(
        nint parent,
        string? name = null,
        string? className = null,
        int? controlId = null,
        FindWindowOptions flags = FindWindowOptions.None,
        Func<WindowHandle, bool>? also = null
    )
    {
        _parent = parent;
        _name = name;
        _className = className;
        _controlId = controlId;
        _flags = flags;
        _also = also;
    }

    /// <summary>Finds the first matching child window.</summary>
    public WindowHandle Find()
    {
        WindowHandle result = default;
        NativeMethods.EnumChildWindows(
            _parent,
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

    /// <summary>Finds all matching child windows.</summary>
    public WindowHandle[] FindAll()
    {
        var list = new List<WindowHandle>();
        NativeMethods.EnumChildWindows(
            _parent,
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

    bool Matches(WindowHandle w)
    {
        if ((_flags & FindWindowOptions.HiddenToo) == 0 && !w.IsVisible)
            return false;

        if (_name is not null && !WildcardMatcher.IsMatch(w.Name, _name, _flags))
            return false;

        if (_className is not null && !WildcardMatcher.IsMatch(w.ClassName, _className, _flags))
            return false;

        if (_controlId.HasValue && w.ControlId != _controlId.Value)
            return false;

        if (_also is not null && !_also(w))
            return false;

        return true;
    }
}
