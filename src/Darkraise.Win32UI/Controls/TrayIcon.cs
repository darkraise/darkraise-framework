namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;

/// <summary>
/// A system tray (notification area) icon. Unlike the visual controls, a <see cref="TrayIcon"/> is not part
/// of a window's control tree — it owns a hidden message-only window and registers a Shell notification icon.
/// Its callbacks are dispatched on the UI thread through the framework message loop, so handlers may freely
/// touch windows and view models.
/// </summary>
/// <remarks>
/// Create one on the UI thread (e.g. from <c>OnStarted</c> or a view model), keep a reference for its lifetime,
/// and <see cref="Dispose"/> it on shutdown so the icon is removed from the tray.
/// </remarks>
public sealed class TrayIcon : IDisposable
{
    // App-defined callback message the shell posts to our window for mouse events on the icon.
    private const uint WM_TRAYICON = NativeConstants.WM_APP + 0x100;
    private const uint IconId = 1;

    private readonly MessageWindow _window;
    private readonly uint _taskbarCreated;

    private AppIcon? _icon;
    private string _tooltip = "";
    private IntPtr _hIcon;
    private bool _added;
    private bool _visible;
    private bool _disposed;

    public TrayIcon()
    {
        _window = new MessageWindow(this);
        _window.CreateHandle("DarkraiseTrayIcon", null, 0, 0, 0, 0, 0, 0, NativeConstants.HWND_MESSAGE);

        // Explorer broadcasts this registered message when it (re)starts; the icon must be re-added or it
        // vanishes after an Explorer crash/restart.
        _taskbarCreated = NativeMethods.RegisterWindowMessage("TaskbarCreated");
    }

    /// <summary>Icon shown in the tray. Reuses the app-icon pipeline (a vector <see cref="IconKind"/> or an image file).</summary>
    public AppIcon? Icon
    {
        get => _icon;
        set
        {
            _icon = value;
            BuildIcon();
            if (_added)
                Send(NativeMethods.NIM_MODIFY, NativeMethods.NIF_ICON);
        }
    }

    /// <summary>Hover tooltip text (truncated to 127 characters by the shell).</summary>
    public string Tooltip
    {
        get => _tooltip;
        set
        {
            _tooltip = value ?? "";
            if (_added)
                Send(NativeMethods.NIM_MODIFY, NativeMethods.NIF_TIP);
        }
    }

    /// <summary>When set, a right-click on the icon shows this menu at the cursor (after <see cref="RightClick"/> fires).</summary>
    public ContextMenu? ContextMenu { get; set; }

    /// <summary>Raised when the icon is clicked with the primary mouse button.</summary>
    public event Action? LeftClick;

    /// <summary>Raised when the icon is double-clicked with the primary mouse button.</summary>
    public event Action? DoubleClick;

    /// <summary>Raised when the icon is clicked with the secondary mouse button.</summary>
    public event Action? RightClick;

    /// <summary>Gets or sets whether the icon is present in the tray.</summary>
    public bool Visible
    {
        get => _visible;
        set
        {
            if (value)
                Show();
            else
                Hide();
        }
    }

    /// <summary>Adds the icon to the tray (idempotent — updates the existing icon if already shown).</summary>
    public void Show()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        Send(
            _added ? NativeMethods.NIM_MODIFY : NativeMethods.NIM_ADD,
            NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP
        );
        _added = true;
        _visible = true;
    }

    /// <summary>Removes the icon from the tray. The instance can be shown again later.</summary>
    public void Hide()
    {
        _visible = false;
        if (!_added)
            return;
        Send(NativeMethods.NIM_DELETE, 0);
        _added = false;
    }

    /// <summary>Rebuilds the icon bitmap (e.g. after a theme change repaints a vector glyph) and pushes it to the tray.</summary>
    public void Refresh()
    {
        BuildIcon();
        if (_added)
            Send(NativeMethods.NIM_MODIFY, NativeMethods.NIF_ICON);
    }

    /// <summary>
    /// Shows a notification. With <see cref="TrayNotificationStyle.Balloon"/> (default) this is the native shell
    /// balloon anchored to the icon (adding the icon first if needed); with <see cref="TrayNotificationStyle.Banner"/>
    /// it is an in-app themed <see cref="NotificationBanner"/> that does not require the icon to be visible.
    /// </summary>
    public void ShowNotification(
        string title,
        string message,
        TrayNotificationIcon icon = TrayNotificationIcon.Info,
        TrayNotificationStyle style = TrayNotificationStyle.Balloon
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (style == TrayNotificationStyle.Banner)
        {
            NotificationBanner.Show(title ?? "", message ?? "", BannerVariant(icon));
            return;
        }

        if (!_added)
            Show();
        SendInfo(title ?? "", message ?? "", InfoFlag(icon));
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Hide();
        _window.Dispose();
        DestroyIcon();
    }

    // ── Internals ──

    private void BuildIcon()
    {
        DestroyIcon();
        if (_icon is null)
            return;

        int size = NativeMethods.GetSystemMetrics(NativeConstants.SM_CXSMICON);
        if (size <= 0)
            size = 16;
        if (_icon.Rasterize(size) is { } px)
            _hIcon = HIconFactory.CreateHIcon(px.Bgra, px.Width, px.Height);
    }

    private void DestroyIcon()
    {
        if (_hIcon == IntPtr.Zero)
            return;
        NativeMethods.DestroyIcon(_hIcon);
        _hIcon = IntPtr.Zero;
    }

    private unsafe void Send(uint nimMessage, uint flags)
    {
        var data = NewData(flags);
        if ((flags & NativeMethods.NIF_TIP) != 0)
            CopyString(data.szTip, 128, _tooltip);
        NativeMethods.Shell_NotifyIcon(nimMessage, ref data);
    }

    private unsafe void SendInfo(string title, string message, uint infoFlags)
    {
        var data = NewData(NativeMethods.NIF_INFO);
        CopyString(data.szInfoTitle, 64, title);
        CopyString(data.szInfo, 256, message);
        data.dwInfoFlags = infoFlags;
        NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_MODIFY, ref data);
    }

    private unsafe NOTIFYICONDATAW NewData(uint flags) =>
        new()
        {
            cbSize = (uint)sizeof(NOTIFYICONDATAW),
            hWnd = _window.Handle,
            uID = IconId,
            uFlags = flags,
            uCallbackMessage = WM_TRAYICON,
            hIcon = _hIcon,
        };

    private static unsafe void CopyString(char* dest, int capacity, string? value)
    {
        int n = Math.Min(value?.Length ?? 0, capacity - 1);
        for (int i = 0; i < n; i++)
            dest[i] = value![i];
        dest[n] = '\0';
    }

    private static uint InfoFlag(TrayNotificationIcon icon) =>
        icon switch
        {
            TrayNotificationIcon.Info => NativeMethods.NIIF_INFO,
            TrayNotificationIcon.Warning => NativeMethods.NIIF_WARNING,
            TrayNotificationIcon.Error => NativeMethods.NIIF_ERROR,
            _ => NativeMethods.NIIF_NONE,
        };

    private static SemanticVariant BannerVariant(TrayNotificationIcon icon) =>
        icon switch
        {
            TrayNotificationIcon.Info => SemanticVariant.Info,
            TrayNotificationIcon.Warning => SemanticVariant.Warning,
            TrayNotificationIcon.Error => SemanticVariant.Destructive,
            _ => SemanticVariant.Default,
        };

    private IntPtr OnWndProc(uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_TRAYICON)
        {
            // Version-0 callback: lParam's low word is the mouse message; the shell synthesizes it.
            uint mouse = (uint)(lParam.ToInt64() & 0xFFFF);
            switch (mouse)
            {
                case NativeConstants.WM_LBUTTONUP:
                    LeftClick?.Invoke();
                    break;
                case NativeConstants.WM_LBUTTONDBLCLK:
                    DoubleClick?.Invoke();
                    break;
                case NativeConstants.WM_RBUTTONUP:
                    RightClick?.Invoke();
                    if (ContextMenu is { Items.Count: > 0 })
                        ContextMenu.Show(_window.Handle);
                    break;
            }
            return IntPtr.Zero;
        }

        if (msg == _taskbarCreated && _visible)
        {
            _added = false;
            Show();
            return IntPtr.Zero;
        }

        return NativeMethods.DefWindowProcW(_window.Handle, msg, wParam, lParam);
    }

    private sealed class MessageWindow(TrayIcon owner) : NativeWindow
    {
        protected override IntPtr WndProc(uint msg, IntPtr wParam, IntPtr lParam) => owner.OnWndProc(msg, wParam, lParam);
    }
}
