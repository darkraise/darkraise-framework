using System.Runtime.Versioning;
using Darkraise.Win32UI.Automation.Interop;

namespace Darkraise.Win32UI.Automation.Os;

/// <summary>
/// Win32 popup context menu wrapper. Zero external dependencies.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class PopupMenu : IDisposable
{
    readonly nint _hMenu;
    readonly Dictionary<int, Action?> _clickHandlers = [];
    readonly Dictionary<int, Action<bool>?> _toggleHandlers = [];
    readonly Dictionary<int, bool> _checkedState = [];
    int _nextId = 1;
    bool _disposed;

    /// <summary>Creates a new popup menu.</summary>
    public PopupMenu()
    {
        _hMenu = NativeMethods.CreatePopupMenu();
    }

    /// <summary>Adds a text menu item.</summary>
    /// <param name="text">Display text of the item.</param>
    /// <param name="onClick">Optional callback when the item is selected.</param>
    /// <returns>The menu item identifier.</returns>
    public int Add(string text, Action? onClick = null)
    {
        var id = _nextId++;
        NativeMethods.AppendMenuW(_hMenu, NativeMethods.MF_STRING, (nuint)id, text);
        _clickHandlers[id] = onClick;
        return id;
    }

    /// <summary>Adds a submenu.</summary>
    /// <param name="text">Display text of the submenu.</param>
    /// <param name="submenu">The submenu to attach.</param>
    /// <returns>The menu item identifier.</returns>
    public int Add(string text, PopupMenu submenu)
    {
        var id = _nextId++;
        NativeMethods.AppendMenuW(_hMenu, NativeMethods.MF_POPUP | NativeMethods.MF_STRING, (nuint)submenu._hMenu, text);
        return id;
    }

    /// <summary>Adds a separator line.</summary>
    public void AddSeparator()
    {
        NativeMethods.AppendMenuW(_hMenu, NativeMethods.MF_SEPARATOR, 0, null);
    }

    /// <summary>Adds a checkable menu item.</summary>
    /// <param name="text">Display text of the item.</param>
    /// <param name="isChecked">Initial checked state.</param>
    /// <param name="onToggle">Optional callback with the new checked state.</param>
    /// <returns>The menu item identifier.</returns>
    public int AddCheck(string text, bool isChecked, Action<bool>? onToggle = null)
    {
        var id = _nextId++;
        uint flags = NativeMethods.MF_STRING | (isChecked ? NativeMethods.MF_CHECKED : NativeMethods.MF_UNCHECKED);
        NativeMethods.AppendMenuW(_hMenu, flags, (nuint)id, text);
        _toggleHandlers[id] = onToggle;
        _checkedState[id] = isChecked;
        return id;
    }

    /// <summary>
    /// Shows the popup menu at the specified screen position and waits for selection.
    /// </summary>
    /// <param name="x">Screen X coordinate, or null to use the mouse position.</param>
    /// <param name="y">Screen Y coordinate, or null to use the mouse position.</param>
    /// <returns>The selected item ID, or -1 if the menu was cancelled.</returns>
    public int Show(int? x = null, int? y = null)
    {
        int posX,
            posY;
        if (x.HasValue && y.HasValue)
        {
            posX = x.Value;
            posY = y.Value;
        }
        else
        {
            NativeMethods.GetCursorPos(out var pt);
            posX = pt.X;
            posY = pt.Y;
        }

        // Create a temporary hidden window to own the menu
        var className = $"DarkraiseMenu_{Environment.TickCount64}";
        NativeMethods.WndProc wndProc = NativeMethods.DefWindowProcW;
        var wc = new WNDCLASS { LpfnWndProc = wndProc, LpszClassName = className };
        NativeMethods.RegisterClassW(ref wc);

        var hwnd = NativeMethods.CreateWindowExW(0, className, null, 0, 0, 0, 0, 0, 0, 0, 0, 0);

        int result = NativeMethods.TrackPopupMenuEx(
            _hMenu,
            NativeMethods.TPM_RETURNCMD | NativeMethods.TPM_NONOTIFY | NativeMethods.TPM_LEFTALIGN,
            posX,
            posY,
            hwnd,
            0
        );

        NativeMethods.DestroyWindow(hwnd);

        if (result > 0)
        {
            if (_clickHandlers.TryGetValue(result, out var onClick))
                onClick?.Invoke();

            if (_toggleHandlers.TryGetValue(result, out var onToggle))
            {
                // Toggle check state tracked internally to avoid relying on CheckMenuItem return value
                var wasChecked = _checkedState.TryGetValue(result, out var current) && current;
                var nowChecked = !wasChecked;
                _checkedState[result] = nowChecked;
                NativeMethods.CheckMenuItem(
                    _hMenu,
                    (uint)result,
                    NativeMethods.MF_BYCOMMAND | (nowChecked ? NativeMethods.MF_CHECKED : NativeMethods.MF_UNCHECKED)
                );
                onToggle?.Invoke(nowChecked);
            }
        }

        // prevent GC of wndProc before we're done
        GC.KeepAlive(wndProc);

        return result > 0 ? result : -1;
    }

    /// <summary>Destroys the menu and releases resources.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        NativeMethods.DestroyMenu(_hMenu);
    }
}
