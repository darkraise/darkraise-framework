using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Automation.Triggers;

/// <summary>
/// Low-level Windows hook wrapper for keyboard and mouse events.
/// </summary>
public sealed class LowLevelHook : IDisposable
{
    nint _hookHandle;
    HookProc? _hookProc; // prevent GC of delegate
    bool _disposed;

    /// <summary>
    /// Installs a low-level keyboard hook.
    /// </summary>
    /// <param name="callback">Callback invoked on key events. Return true to block the event.</param>
    public static LowLevelHook SetKeyboardHook(Func<KeyboardHookData, bool> callback)
    {
        var hook = new LowLevelHook();
        hook._hookProc = (nCode, wParam, lParam) =>
        {
            if (nCode >= 0)
            {
                // Never let an exception escape a hook proc: Windows may silently drop
                // the hook or the process may crash.
                try
                {
                    var data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                    var hookData = new KeyboardHookData(
                        (KeyCode)data.VkCode,
                        data.ScanCode,
                        (int)wParam == NativeConstants.WM_KEYUP || (int)wParam == NativeConstants.WM_SYSKEYUP,
                        (data.Flags & 0x20) != 0, // LLKHF_ALTDOWN
                        (data.Flags & 0x10) != 0 // LLKHF_INJECTED
                    );
                    if (callback(hookData))
                        return 1;
                }
                catch (Exception ex)
                {
                    AutomationFaults.Report("Keyboard hook callback", ex);
                }
            }
            return NativeMethods.CallNextHookEx(hook._hookHandle, nCode, wParam, lParam);
        };
        hook._hookHandle = NativeMethods.SetWindowsHookExW(
            NativeConstants.WH_KEYBOARD_LL,
            hook._hookProc,
            NativeMethods.GetModuleHandle(null),
            0
        );
        if (hook._hookHandle == 0)
            throw new AutomationException("Failed to set keyboard hook");
        return hook;
    }

    /// <summary>
    /// Installs a low-level mouse hook.
    /// </summary>
    /// <param name="callback">Callback invoked on mouse events. Return true to block the event.</param>
    public static LowLevelHook SetMouseHook(Func<MouseHookData, bool> callback)
    {
        var hook = new LowLevelHook();
        hook._hookProc = (nCode, wParam, lParam) =>
        {
            if (nCode >= 0)
            {
                try
                {
                    var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    var hookData = new MouseHookData(
                        new AutoPoint(data.Point.X, data.Point.Y),
                        (uint)wParam,
                        data.MouseData,
                        data.Flags
                    );
                    if (callback(hookData))
                        return 1;
                }
                catch (Exception ex)
                {
                    AutomationFaults.Report("Mouse hook callback", ex);
                }
            }
            return NativeMethods.CallNextHookEx(hook._hookHandle, nCode, wParam, lParam);
        };
        hook._hookHandle = NativeMethods.SetWindowsHookExW(
            NativeConstants.WH_MOUSE_LL,
            hook._hookProc,
            NativeMethods.GetModuleHandle(null),
            0
        );
        if (hook._hookHandle == 0)
            throw new AutomationException("Failed to set mouse hook");
        return hook;
    }

    /// <summary>Removes the hook.</summary>
    public void Unhook()
    {
        if (_hookHandle != 0)
        {
            NativeMethods.UnhookWindowsHookEx(_hookHandle);
            _hookHandle = 0;
            _hookProc = null;
        }
    }

    ~LowLevelHook()
    {
        Dispose(false);
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            if (_hookHandle != 0)
            {
                NativeMethods.UnhookWindowsHookEx(_hookHandle);
                _hookHandle = 0;
            }
            if (disposing)
                _hookProc = null;
            _disposed = true;
        }
    }
}

/// <summary>Keyboard hook event data.</summary>
public readonly record struct KeyboardHookData(
    KeyCode Key,
    uint ScanCode,
    bool IsKeyUp,
    bool IsAltDown,
    bool IsInjected = false
);

/// <summary>Mouse hook event data.</summary>
public readonly record struct MouseHookData(AutoPoint Position, uint MessageId, uint MouseData, uint Flags)
{
    public bool IsLeftDown => MessageId == NativeConstants.WM_LBUTTONDOWN;
    public bool IsLeftUp => MessageId == NativeConstants.WM_LBUTTONUP;
    public bool IsRightDown => MessageId == NativeConstants.WM_RBUTTONDOWN;
    public bool IsRightUp => MessageId == NativeConstants.WM_RBUTTONUP;
    public bool IsMiddleDown => MessageId == NativeConstants.WM_MBUTTONDOWN;
    public bool IsMiddleUp => MessageId == NativeConstants.WM_MBUTTONUP;
    public bool IsMove => MessageId == NativeConstants.WM_MOUSEMOVE;
    public bool IsWheel => MessageId == NativeConstants.WM_MOUSEWHEEL;
    public int WheelDelta => IsWheel ? (short)(MouseData >> 16) : 0;
}
