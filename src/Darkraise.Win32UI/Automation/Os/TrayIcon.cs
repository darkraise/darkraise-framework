using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Darkraise.Win32UI.Automation.Interop;

namespace Darkraise.Win32UI.Automation.Os;

/// <summary>
/// System tray notification icon. Creates a hidden message-only window to receive tray messages.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class TrayIcon : IDisposable
{
    nint _hwnd;
    bool _visible;
    bool _disposed;
    NativeMethods.WndProc? _wndProc;
    Thread? _thread;

    /// <summary>Callback invoked when the tray icon is left-clicked.</summary>
    public Action? OnClick { get; set; }

    /// <summary>Callback invoked when the tray icon is double-clicked.</summary>
    public Action? OnDoubleClick { get; set; }

    /// <summary>Callback invoked when the tray icon is right-clicked.</summary>
    public Action? OnRightClick { get; set; }

    /// <summary>Gets or sets whether the tray icon is visible.</summary>
    public bool Visible
    {
        get => _visible;
        set
        {
            if (value)
                ShowInternal();
            else
                HideInternal();
        }
    }

    /// <summary>Gets or sets the tooltip text.</summary>
    public string Tooltip { get; set; } = "";

    /// <summary>Creates and shows the tray icon.</summary>
    public void Show()
    {
        if (_disposed || _hwnd != 0)
            return;

        var ready = new ManualResetEventSlim(false);

        _thread = new Thread(() =>
        {
            var className = $"DarkraiseTray_{Environment.TickCount64}";
            _wndProc = (hWnd, msg, wParam, lParam) =>
            {
                if (msg == NativeMethods.WM_TRAYICON)
                {
                    var mouseMsg = (uint)(lParam & 0xFFFF);
                    if (mouseMsg == NativeConstants.WM_LBUTTONUP)
                        OnClick?.Invoke();
                    else if (mouseMsg == NativeConstants.WM_LBUTTONDBLCLK)
                        OnDoubleClick?.Invoke();
                    else if (mouseMsg == NativeConstants.WM_RBUTTONUP)
                        OnRightClick?.Invoke();
                    return 0;
                }
                return NativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
            };

            var wc = new WNDCLASS { LpfnWndProc = _wndProc, LpszClassName = className };
            NativeMethods.RegisterClassW(ref wc);

            _hwnd = NativeMethods.CreateWindowExW(0, className, null, 0, 0, 0, 0, 0, 0, 0, 0, 0);
            ShowInternal();

            ready.Set();

            while (NativeMethods.GetMessageW(out var msg, 0, 0, 0) > 0)
            {
                NativeMethods.TranslateMessage(ref msg);
                NativeMethods.DispatchMessageW(ref msg);
            }
        });
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.IsBackground = true;
        _thread.Start();
        ready.Wait(5000);
    }

    /// <summary>Hides and removes the tray icon.</summary>
    public void Hide()
    {
        HideInternal();
        if (_hwnd != 0)
        {
            NativeMethods.PostMessageW(_hwnd, NativeConstants.WM_QUIT, 0, 0);
            _hwnd = 0;
        }
    }

    /// <summary>Removes the tray icon and releases resources.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Hide();
        _thread?.Join(TimeSpan.FromSeconds(2));
        _wndProc = null;
    }

    void ShowInternal()
    {
        if (_hwnd == 0)
            return;
        var nid = CreateNotifyIconData();
        nid.UFlags = NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP;
        nid.UCallbackMessage = NativeMethods.WM_TRAYICON;
        nid.HIcon = NativeMethods.LoadIconW(0, NativeMethods.IDI_APPLICATION);
        nid.SzTip = Tooltip.Length > 127 ? Tooltip[..127] : Tooltip;
        NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_ADD, ref nid);
        _visible = true;
    }

    void HideInternal()
    {
        if (_hwnd == 0 || !_visible)
            return;
        var nid = CreateNotifyIconData();
        NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_DELETE, ref nid);
        _visible = false;
    }

    NOTIFYICONDATA CreateNotifyIconData()
    {
        return new NOTIFYICONDATA
        {
            CbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
            HWnd = _hwnd,
            UID = 1,
        };
    }
}
