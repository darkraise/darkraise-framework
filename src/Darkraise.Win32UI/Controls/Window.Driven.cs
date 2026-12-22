using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Controls;

/// <summary>Settings for a window driven by posted input (a proof harness) rather than by a person.</summary>
public partial class Window
{
    /// <summary>
    /// Whether the window asks Windows for <c>WM_MOUSELEAVE</c> when the pointer leaves it (true by default). A window
    /// driven by posted mouse messages turns it off: the real cursor is elsewhere, so Windows would report the pointer
    /// gone at once and a posted move could never leave anything hovered.
    /// </summary>
    public bool TracksMouseLeave { get; set; } = true;

    /// <summary>
    /// For a process whose windows are driven by posted input: answers whether a key is down (true or false), or
    /// null to ask the keyboard. A posted key message carries no modifier state, and the thread's key state the
    /// controls read follows the machine's real keyboard, so a key someone presses at the machine (or another
    /// program's synthesized input) would reach a driven window as a modifier the driver never pressed. The driver
    /// answers for the keys it drives instead. Null by default.
    /// </summary>
    public static Func<int, bool?>? DrivenKeyState { get; set; }

    /// <summary>
    /// For a driven process that must put nothing on screen: popup windows (popovers, dropdowns, tooltips, menus,
    /// notification banners) are created and run as usual, but are never made visible. They are top-level windows of
    /// their own, so hiding the window they belong to does not hide them. Off by default: an app whose window starts
    /// hidden (one that lives in the tray) still wants its menus seen.
    /// </summary>
    public static bool DrivenPopupsOffScreen { get; set; }

    /// <summary>
    /// For a driven process that measures painting: a window that would stay hidden is shown cloaked instead. Windows
    /// paints and presents it like any shown window (a hidden one gets no WM_PAINT at all), while the desktop's
    /// compositor leaves it out of the screen. Where it cannot be cloaked it stays hidden. Takes effect with
    /// <see cref="DrivenWithoutFocus"/> and <see cref="DrivenPopupsOffScreen"/>; popups stay hidden. Off by default.
    /// </summary>
    public static bool DrivenCloaked { get; set; }

    /// <summary>
    /// For a driven process: the display scale its windows take (1.5 is 150 %), whatever the monitor's own, or null to ask
    /// the monitor. The size of a window, its layout, its drawing, the pointer and <see cref="CaptureClient"/> follow it.
    /// Set it before the first window is created. Null by default.
    /// </summary>
    public static float? DrivenMonitorScale { get; set; }

    private const int DwmwaCloak = 13;

    /// <summary>Cloaks this window before it is shown; false when the compositor refused, and then it must not be shown.</summary>
    private bool TryCloak()
    {
        int on = 1;
        return NativeMethods.DwmSetWindowAttribute(Handle, DwmwaCloak, ref on, sizeof(int)) >= 0;
    }

    /// <summary>
    /// For a process driven by posted input: the pointer's position in screen pixels, or null to ask the real cursor.
    /// A posted mouse message does not move the cursor, so whatever reads it (a tooltip anchored to the pointer, a
    /// context menu opening under it) would follow the person's mouse instead of the driver's. Null by default.
    /// </summary>
    public static Func<(int X, int Y)?>? DrivenCursorPosition { get; set; }

    /// <summary>
    /// For a process driven by posted input beside a person at work: none of its windows ever becomes the active or the
    /// foreground window or takes the machine's keyboard. SetFocus, SetForegroundWindow and showing a window each
    /// activate it, hidden or not, and Windows lets a freshly started process take the foreground; a hidden window
    /// would then swallow what the person types and, when they click back, lose its popovers and its mouse capture.
    /// <para>The window goes on believing it has both: it stays active, and focus moves between its fields with the
    /// same WM_KILLFOCUS and WM_SETFOCUS messages SetFocus sends, so carets, focus rings and key routing are those of a
    /// focused window. Posted input reaches it as before.</para>
    /// <para>Set it on the UI thread before the first window is created. Calls in the framework are answered here;
    /// anything else on the thread (a native edit field, a system dialog) is refused by a CBT hook. Off by default.</para>
    /// </summary>
    public static bool DrivenWithoutFocus
    {
        get => _drivenWithoutFocus;
        set
        {
            if (_drivenWithoutFocus == value)
                return;
            _drivenWithoutFocus = value;
            if (value)
                _focusHook = InstallFocusHook();
            else if (_focusHook != 0)
                _ = UnhookWindowsHookEx(Interlocked.Exchange(ref _focusHook, 0));
        }
    }

    private static bool _drivenWithoutFocus;
    private static nint _focusHook;
    private static IntPtr _drivenFocus;
    private static IntPtr _drivenActive;

    /// <summary>How often something other than the framework's own calls asked for the focus or an activation and was refused.</summary>
    public static int DrivenFocusRefusals { get; private set; }

    /// <summary>SetFocus, or its messages alone for a process that must not take the keyboard (<see cref="DrivenWithoutFocus"/>).</summary>
    internal static void TakeNativeFocus(IntPtr handle)
    {
        if (!_drivenWithoutFocus)
        {
            NativeMethods.SetFocus(handle);
            return;
        }

        if (handle == _drivenFocus || !NativeMethods.IsWindow(handle))
            return;
        IntPtr before = NativeMethods.IsWindow(_drivenFocus) ? _drivenFocus : IntPtr.Zero;
        _drivenFocus = handle;
        _drivenActive = GetAncestor(handle, GaRoot);
        if (before != IntPtr.Zero)
            NativeMethods.SendMessage(before, NativeConstants.WM_KILLFOCUS, handle, IntPtr.Zero);
        // The window losing the focus may have passed it on from its handler, as it may with SetFocus.
        if (_drivenFocus == handle)
            NativeMethods.SendMessage(handle, NativeConstants.WM_SETFOCUS, before, IntPtr.Zero);
    }

    /// <summary>SetForegroundWindow, or only a note of the window for a process that must not take the foreground.</summary>
    internal static void TakeForeground(IntPtr handle)
    {
        if (_drivenWithoutFocus)
            _drivenActive = handle;
        else
            NativeMethods.SetForegroundWindow(handle);
    }

    /// <summary>The window with the keyboard focus, as this process sees it.</summary>
    internal static IntPtr NativeFocus() => _drivenWithoutFocus ? _drivenFocus : NativeMethods.GetFocus();

    /// <summary>The foreground window; for a process that never is, the one of its own it would have been.</summary>
    internal static IntPtr ForegroundWindow() => _drivenWithoutFocus ? _drivenActive : NativeMethods.GetForegroundWindow();

    /// <summary>SWP_NOACTIVATE for a process that must not activate its windows, else nothing.</summary>
    internal static uint DrivenNoActivate => _drivenWithoutFocus ? NativeConstants.SWP_NOACTIVATE : 0u;

    /// <summary>How a window is shown: an activating mode gives way to one that does not, or to none on screen.</summary>
    private static WindowShowMode DrivenShowMode(WindowShowMode asked) =>
        !_drivenWithoutFocus || (asked == WindowShowMode.Hidden && !DrivenCloaked) ? asked
        : DrivenPopupsOffScreen && !DrivenCloaked ? WindowShowMode.Hidden
        : WindowShowMode.Inactive;

    private static unsafe nint InstallFocusHook() => SetWindowsHookExW(WhCbt, &RefuseFocus, 0, GetCurrentThreadId());

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint RefuseFocus(int code, nint wParam, nint lParam)
    {
        if (code is HcbtActivate or HcbtSetFocus)
        {
            DrivenFocusRefusals++;
            return 1;
        }

        return CallNextHookEx(0, code, wParam, lParam);
    }

    private const int WhCbt = 5;
    private const int HcbtActivate = 5;
    private const int HcbtSetFocus = 9;
    private const uint GaRoot = 2;

    /// <summary>
    /// For a process driven by posted input: its window that has the keyboard as the process sees it (a dialog is a window of
    /// its own), or null when none of its shown windows has it. A driver posts its keys there.
    /// </summary>
    public static Window? DrivenFocusedWindow =>
        _drivenWithoutFocus ? _liveWindows.Find(w => w.Handle != IntPtr.Zero && w.Handle == _drivenActive) : null;

    private static readonly byte[] DrivenState = new byte[256];

    /// <summary>
    /// Writes the driver's keys into the thread's key state just before a key message is translated and handled:
    /// TranslateMessage and native edit fields read that state, not <see cref="DrivenKeyState"/>, and it can change
    /// under the driver between posting a key and its turn in the queue. Every key it answers for is written, with
    /// no toggle on (a Caps Lock at the machine would change the letters a posted key makes).
    /// </summary>
    internal static void ApplyDrivenKeys()
    {
        if (DrivenKeyState is not { } driven || !GetKeyboardState(DrivenState))
            return;
        bool changed = false;
        for (int vk = 1; vk < DrivenState.Length; vk++)
        {
            if (driven(vk) is not { } down)
                continue;
            byte value = (byte)(down ? 0x80 : 0);
            if (value != DrivenState[vk])
            {
                DrivenState[vk] = value;
                changed = true;
            }
        }

        if (changed)
            _ = SetKeyboardState(DrivenState);
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetKeyboardState([Out] byte[] state);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetKeyboardState([In] byte[] state);

    [LibraryImport("user32.dll")]
    private static unsafe partial nint SetWindowsHookExW(
        int id,
        delegate* unmanaged[Stdcall]<int, nint, nint, nint> procedure,
        nint module,
        uint thread
    );

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnhookWindowsHookEx(nint hook);

    [LibraryImport("user32.dll")]
    private static partial nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetAncestor(IntPtr window, uint flags);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();
}
