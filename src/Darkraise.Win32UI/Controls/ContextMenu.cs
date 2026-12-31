namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;

public class ContextMenu : IDisposable
{
    private MenuPopup? _popup;

    public List<MenuItem> Items { get; } = [];

    /// <summary>
    /// Raised each time before the menu opens, for one whose <see cref="Items"/> depend on what there is by then: the listener
    /// fills them. Without items nothing opens. What changes later is for the next time.
    /// </summary>
    public event Action? Opening;

    /// <summary>
    /// Raised once each time an open menu closes, for any reason: a chosen item, Esc, a click elsewhere,
    /// the application losing the foreground, or <see cref="Close"/>. A chosen item's command runs after
    /// this event, because the menu dismisses before it executes.
    /// </summary>
    public event Action? Closed;

    /// <summary>
    /// Whether the menu fades out as it closes (default <c>true</c>). Turn it off for a menu whose commands capture the
    /// screen: the fade outlives the close, so a capture a command takes as it starts would still hold the menu.
    /// </summary>
    public bool FadesOut { get; set; } = true;

    /// <summary>The row highlighted when the menu opens, as a select's list opens on its chosen option; none when null.</summary>
    internal int? OpensOn { get; init; }

    /// <summary>
    /// Render this menu to premultiplied BGRA (4 bytes/pixel, row-major from the top) at the size it
    /// would open at, WITHOUT showing it. Null when the menu is empty or the host has no Direct2D.
    /// <para>For documentation and verification captures. Showing a real popup to photograph it would
    /// take mouse capture and put a window on screen, which a hidden capture run must not do.</para>
    /// </summary>
    public byte[]? RenderToBitmap(out int width, out int height)
    {
        width = 0;
        height = 0;
        if (Items.Count == 0)
            return null;

        var popup = new MenuPopup(Items, onDismiss: null);
        if (popup.RenderOffscreen() is not { } rendered)
            return null;

        width = rendered.Width;
        height = rendered.Height;
        return rendered.Bgra;
    }

    /// <summary>
    /// Show the context menu at the given screen coordinates. <paramref name="trigger"/> — the
    /// control that invoked the menu (a grid, a tree, a field) — is optional for back-compat but
    /// is what Esc-close returns focus to and what scopes the menu to an owner window's Esc stack;
    /// omitting it means Esc cannot close this menu.
    /// </summary>
    public void Show(IntPtr parentHwnd, int screenX, int screenY, Control? trigger = null)
    {
        Close();
        Opening?.Invoke();
        if (Items.Count == 0)
            return;

        _popup = new MenuPopup(Items, Close)
        {
            OwnerHandle = parentHwnd,
            OwnerWindow = trigger?.OwnerWindow ?? trigger?.FindOwnerWindow(),
            Trigger = trigger,
            FadesOut = FadesOut,
        };
        if (HwndFreeOpenForTest)
        {
            OpenedAtForTest = (screenX, screenY);
            return;
        }
        _popup.Show(screenX, screenY);
        // Once the popup has its size, so that a long menu scrolls to the row.
        if (OpensOn is { } row)
            _popup?.Highlight(row);
    }

    /// <summary>
    /// Show the context menu at the current cursor position.
    /// </summary>
    public void Show(IntPtr parentHwnd, Control? trigger = null)
    {
        var pt = PointerPosition();
        Show(parentHwnd, pt.X, pt.Y, trigger);
    }

    /// <summary>
    /// Pointer invocation (a right-click): open the menu at the current cursor position, owned by
    /// <paramref name="trigger"/>'s window. Esc-close returns focus to <paramref name="trigger"/>.
    /// </summary>
    public void ShowAtPointer(Control trigger)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        var window = trigger.OwnerWindow ?? trigger.FindOwnerWindow();
        Show(window?.Handle ?? IntPtr.Zero, trigger);
    }

    private (int X, int Y) PointerPosition()
    {
        if (PointerPositionForTest is { } pointer)
            return pointer();
        InputState.GetCursorPos(out var pt);
        return (pt.X, pt.Y);
    }

    /// <summary>
    /// Keyboard invocation (Shift+F10 / Menu key): open the menu anchored to <paramref name="control"/>'s
    /// own rect (BottomStart), NOT the pointer, with the first enabled row highlighted (overlays.md:335,
    /// :308-309). Esc-close returns focus to <paramref name="control"/>.
    /// </summary>
    public void ShowAtControl(Control control)
    {
        Close();
        Opening?.Invoke();
        if (Items.Count == 0)
            return;

        var (host, rect) = ControlScreenRect(control);
        _popup = new MenuPopup(Items, Close)
        {
            OwnerHandle = host,
            OwnerWindow = control.OwnerWindow ?? control.FindOwnerWindow(),
            Trigger = control,
            FadesOut = FadesOut,
        };
        _popup.HighlightFirstEnabled();
        // A control with no HWND host (unit tests only) has nowhere on screen to place the popup;
        // the highlighted state is still set so the keyboard-invocation logic is testable HWND-free.
        if (host != IntPtr.Zero)
            _popup.Show(rect, PopoverPlacement.BottomStart);
    }

    /// <summary>The control's screen rect together with the HWND whose monitor it lives on — or a
    /// zero handle with tree-space coordinates when no HWND ancestor exists (tests).</summary>
    private static (IntPtr Host, RECT Rect) ControlScreenRect(Control control)
    {
        if (!control.IsVisualNode && control.Handle != IntPtr.Zero)
        {
            NativeMethods.GetWindowRect(control.Handle, out var r);
            return (control.Handle, r);
        }

        int ax = 0,
            ay = 0;
        IntPtr host = IntPtr.Zero;
        for (Control? c = control; c is not null; c = c.Parent)
        {
            if ((c is Window || c is Popover) && c.Handle != IntPtr.Zero)
            {
                host = c.Handle;
                break;
            }
            ax += c.X;
            ay += c.Y;
        }

        if (host == IntPtr.Zero)
            return (
                IntPtr.Zero,
                new RECT
                {
                    Left = control.X,
                    Top = control.Y,
                    Right = control.X + control.Width,
                    Bottom = control.Y + control.Height,
                }
            );

        float hs = DpiUtil.ScaleFor(host);
        var pt = new POINT { X = DpiUtil.ToPhysical(ax, hs), Y = DpiUtil.ToPhysical(ay, hs) };
        NativeMethods.ClientToScreen(host, ref pt);
        return (
            host,
            new RECT
            {
                Left = pt.X,
                Top = pt.Y,
                Right = pt.X + DpiUtil.ToPhysical(control.Width, hs),
                Bottom = pt.Y + DpiUtil.ToPhysical(control.Height, hs),
            }
        );
    }

    public void Close()
    {
        var popup = _popup;
        _popup = null;
        popup?.CloseAll();
        if (popup is not null)
            Closed?.Invoke();
    }

    /// <summary>Closes the menu and releases its popup.</summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases the popup when <paramref name="disposing"/> is true.</summary>
    protected virtual void Dispose(bool disposing)
    {
        if (!disposing)
            return;
        var popup = _popup;
        Close();
        popup?.Dispose();
    }

    internal MenuPopup? PopupForTest => _popup;

    // Replaces the cursor, which a test cannot place.
    internal Func<(int X, int Y)>? PointerPositionForTest { get; set; }

    // Opens build the popup but create no popup window; OpenedAtForTest is where it would have opened.
    internal bool HwndFreeOpenForTest { get; set; }

    internal (int X, int Y)? OpenedAtForTest { get; private set; }
}
