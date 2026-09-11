namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;

/// <summary>
/// A system tray (notification area) icon. Unlike the visual controls, a <see cref="TrayIcon"/> is not part
/// of a window's control tree — it owns a hidden top-level window and registers a Shell notification icon.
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

    private readonly MessageWindow? _window;
    private readonly Func<uint, uint, bool>? _sendForTest;
    private readonly uint _taskbarCreated;

    private AppIcon? _icon;
    private string _tooltip = "";
    private IntPtr _hIcon;
    private bool _added;
    private bool _visible;
    private bool _disposed;

    public TrayIcon()
    {
        _taskbarCreated = NativeMethods.RegisterWindowMessage("TaskbarCreated");
        if (_taskbarCreated == 0)
            throw new InvalidOperationException("The tray recovery message could not be registered.");
        _window = new MessageWindow(this);
        // Message-only windows are excluded from Explorer's TaskbarCreated broadcast.
        _window.CreateHandle("DarkraiseTrayIcon", null, 0, 0, 0, 0, 0, 0, IntPtr.Zero);
    }

    internal TrayIcon(Func<uint, uint, bool> sendForTest)
    {
        _sendForTest = sendForTest;
        _taskbarCreated = 0xc000;
    }

    internal void TaskbarCreatedForTest() => OnWndProc(_taskbarCreated, IntPtr.Zero, IntPtr.Zero);

    /// <summary>Raised if an Explorer recovery or visible icon update fails.</summary>
    public event Action? RegistrationFailed;

    /// <summary>Icon shown in the tray. Reuses the app-icon pipeline (a vector <see cref="IconKind"/> or an image file).</summary>
    public AppIcon? Icon
    {
        get => _icon;
        set
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _icon = value;
            BuildIcon();
            UpdateRegistration(NativeMethods.NIF_ICON);
        }
    }

    /// <summary>Hover tooltip text (truncated to 127 characters by the shell).</summary>
    public string Tooltip
    {
        get => _tooltip;
        set
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _tooltip = value ?? "";
            UpdateRegistration(NativeMethods.NIF_TIP);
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
        if (!TryShow())
            throw new InvalidOperationException("The system tray icon could not be registered.");
    }

    /// <summary>Register or update the icon, returning false if the shell rejects it.</summary>
    public bool TryShow()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        bool added = Send(
            _added ? NativeMethods.NIM_MODIFY : NativeMethods.NIM_ADD,
            NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP
        );
        _added = _visible = added;
        return added;
    }

    /// <summary>Removes the icon from the tray. The instance can be shown again later.</summary>
    public void Hide()
    {
        if (!TryHide())
            throw new InvalidOperationException("The system tray icon could not be removed.");
    }

    /// <summary>Remove the icon, preserving visible state when removal fails.</summary>
    public bool TryHide()
    {
        if (_added && !Send(NativeMethods.NIM_DELETE, 0))
            return false;
        _added = _visible = false;
        return true;
    }

    /// <summary>Rebuilds the icon bitmap (e.g. after a theme change repaints a vector glyph) and pushes it to the tray.</summary>
    public void Refresh()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        BuildIcon();
        UpdateRegistration(NativeMethods.NIF_ICON);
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
        try
        {
            TryHide();
        }
        finally
        {
            _added = _visible = false;
            try
            {
                _window?.Dispose();
            }
            finally
            {
                DestroyIcon();
            }
        }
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

    private void UpdateRegistration(uint flags)
    {
        if (!_added || Send(NativeMethods.NIM_MODIFY, flags))
            return;
        _added = _visible = false;
        RegistrationFailed?.Invoke();
    }

    private unsafe bool Send(uint nimMessage, uint flags)
    {
        if (_sendForTest is not null)
            return _sendForTest(nimMessage, flags);
        var data = NewData(flags);
        if ((flags & NativeMethods.NIF_TIP) != 0)
            CopyString(new Span<char>(data.szTip, 128), _tooltip);
        return NativeMethods.Shell_NotifyIcon(nimMessage, ref data);
    }

    private unsafe void SendInfo(string title, string message, uint infoFlags)
    {
        var data = NewData(NativeMethods.NIF_INFO);
        CopyString(new Span<char>(data.szInfoTitle, 64), title);
        CopyString(new Span<char>(data.szInfo, 256), message);
        data.dwInfoFlags = infoFlags;
        if (!NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_MODIFY, ref data))
            throw new InvalidOperationException("The tray notification could not be shown.");
    }

    private unsafe NOTIFYICONDATAW NewData(uint flags) =>
        new()
        {
            cbSize = (uint)sizeof(NOTIFYICONDATAW),
            hWnd = (_window?.Handle ?? IntPtr.Zero),
            uID = IconId,
            uFlags = flags,
            uCallbackMessage = WM_TRAYICON,
            hIcon = _hIcon,
        };

    internal static void CopyString(Span<char> destination, string? value)
    {
        int length = Math.Min(value?.Length ?? 0, destination.Length - 1);
        if (length > 0 && length < value!.Length && char.IsHighSurrogate(value[length - 1]) && char.IsLowSurrogate(value[length]))
            length--;
        value.AsSpan(0, length).CopyTo(destination);
        destination[length] = '\0';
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
                        ContextMenu.Show((_window?.Handle ?? IntPtr.Zero));
                    break;
            }
            return IntPtr.Zero;
        }

        if (msg == _taskbarCreated && _visible)
        {
            _added = false;
            if (!TryShow())
                RegistrationFailed?.Invoke();
            return IntPtr.Zero;
        }

        return NativeMethods.DefWindowProcW((_window?.Handle ?? IntPtr.Zero), msg, wParam, lParam);
    }

    private sealed class MessageWindow(TrayIcon owner) : NativeWindow
    {
        protected override IntPtr WndProc(uint msg, IntPtr wParam, IntPtr lParam) => owner.OnWndProc(msg, wParam, lParam);
    }
}
