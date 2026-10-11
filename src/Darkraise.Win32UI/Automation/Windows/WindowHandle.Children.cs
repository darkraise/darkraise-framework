using Darkraise.Win32UI.Automation.Interop;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Windows;

public readonly partial struct WindowHandle
{
    /// <summary>
    /// Finds a child window/control by name, class, and/or control ID.
    /// </summary>
    public WindowHandle Child(
        string? name = null,
        string? className = null,
        int? controlId = null,
        FindWindowOptions flags = FindWindowOptions.None,
        Func<WindowHandle, bool>? also = null
    )
    {
        var finder = new ChildWindowFinder(_handle, name, className, controlId, flags, also);
        return finder.Find();
    }

    /// <summary>
    /// Finds all child windows/controls matching the criteria.
    /// </summary>
    public WindowHandle[] ChildAll(
        string? name = null,
        string? className = null,
        FindWindowOptions flags = FindWindowOptions.None,
        Func<WindowHandle, bool>? also = null
    )
    {
        var finder = new ChildWindowFinder(_handle, name, className, null, flags, also);
        return finder.FindAll();
    }

    /// <summary>
    /// Gets the child window at the specified client coordinates.
    /// </summary>
    public WindowHandle ChildFromPoint(int x, int y) => new(NativeMethods.RealChildWindowFromPoint(_handle, new POINT(x, y)));

    /// <summary>
    /// Gets all direct child windows.
    /// </summary>
    public WindowHandle[] Children
    {
        get
        {
            var list = new List<WindowHandle>();
            var parent = _handle;
            NativeMethods.EnumChildWindows(
                _handle,
                (hWnd, _) =>
                {
                    if (NativeMethods.GetParent(hWnd) == parent)
                        list.Add(new WindowHandle(hWnd));
                    return true;
                },
                0
            );
            return [.. list];
        }
    }

    /// <summary>
    /// Gets all descendant windows (children, grandchildren, etc.).
    /// </summary>
    public WindowHandle[] Descendants
    {
        get
        {
            var list = new List<WindowHandle>();
            NativeMethods.EnumChildWindows(
                _handle,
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

    /// <summary>Gets the child window by dialog control ID.</summary>
    public WindowHandle ChildById(int controlId) => new(NativeMethods.GetDlgItem(_handle, controlId));

    /// <summary>Gets the next sibling window.</summary>
    public WindowHandle NextSibling => new(NativeMethods.GetWindow(_handle, NativeMethods.GW_HWNDNEXT));

    /// <summary>Gets the previous sibling window.</summary>
    public WindowHandle PreviousSibling => new(NativeMethods.GetWindow(_handle, NativeMethods.GW_HWNDPREV));

    /// <summary>Gets the first child window.</summary>
    public WindowHandle FirstChild => new(NativeMethods.GetWindow(_handle, NativeMethods.GW_CHILD));
}
