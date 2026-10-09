using System.Runtime.Versioning;
using Darkraise.Win32UI.Automation.Interop;

namespace Darkraise.Win32UI.Automation.Triggers;

/// <summary>
/// Win32 accessibility event hook wrapper. Uses SetWinEventHook/UnhookWinEvent.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WinEventHook : IDisposable
{
    nint _hook;
    bool _disposed;
    WinEventProc? _procRef; // prevent GC

    WinEventHook(nint hook, WinEventProc procRef)
    {
        _hook = hook;
        _procRef = procRef;
    }

    /// <summary>
    /// Installs a WinEvent hook for the specified event range.
    /// </summary>
    /// <param name="eventMin">Minimum event ID.</param>
    /// <param name="eventMax">Maximum event ID.</param>
    /// <param name="callback">Callback invoked when an event occurs.</param>
    /// <param name="processId">Process ID filter. 0 = all processes.</param>
    /// <param name="threadId">Thread ID filter. 0 = all threads.</param>
    /// <returns>A <see cref="WinEventHook"/> that must be disposed to unhook.</returns>
    public static WinEventHook Hook(
        uint eventMin,
        uint eventMax,
        Action<WinEventArgs> callback,
        uint processId = 0,
        uint threadId = 0
    )
    {
        ArgumentNullException.ThrowIfNull(callback);

        WinEventProc proc = (hHook, eventType, hwnd, objectId, childId, threadIdArg, time) =>
        {
            callback(new WinEventArgs(eventType, hwnd, objectId, childId, threadIdArg, time));
        };

        var hook = NativeMethods.SetWinEventHook(
            eventMin,
            eventMax,
            0,
            proc,
            processId,
            threadId,
            NativeConstants.WINEVENT_OUTOFCONTEXT | NativeConstants.WINEVENT_SKIPOWNPROCESS
        );

        if (hook == IntPtr.Zero)
        {
            // Silently handing back a dead hook means the caller waits forever for events that
            // will never arrive.
            throw new AutomationException(
                $"SetWinEventHook failed for events {eventMin}-{eventMax} "
                    + $"(Win32 error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()})."
            );
        }

        return new WinEventHook(hook, proc);
    }

    /// <summary>Hooks the foreground window change event.</summary>
    public static WinEventHook HookForeground(Action<WinEventArgs> callback) =>
        Hook(NativeConstants.EVENT_SYSTEM_FOREGROUND, NativeConstants.EVENT_SYSTEM_FOREGROUND, callback);

    /// <summary>Hooks the window name change event.</summary>
    public static WinEventHook HookNameChange(Action<WinEventArgs> callback) =>
        Hook(NativeConstants.EVENT_OBJECT_NAMECHANGE, NativeConstants.EVENT_OBJECT_NAMECHANGE, callback);

    /// <summary>Unhooks the event.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_hook != 0)
        {
            NativeMethods.UnhookWinEvent(_hook);
            _hook = 0;
        }
        _procRef = null;
    }
}

/// <summary>Arguments for a WinEvent callback.</summary>
/// <param name="EventType">The event constant (e.g. EVENT_SYSTEM_FOREGROUND).</param>
/// <param name="Hwnd">Handle of the window that triggered the event.</param>
/// <param name="ObjectId">Object ID within the window.</param>
/// <param name="ChildId">Child ID within the object.</param>
/// <param name="ThreadId">Thread that triggered the event.</param>
/// <param name="Time">Event time in milliseconds.</param>
public record WinEventArgs(uint EventType, nint Hwnd, int ObjectId, int ChildId, uint ThreadId, uint Time);

/// <summary>
/// Named constants for common WinEvent types.
/// </summary>
public static class WinEvents
{
    /// <summary>A window has become the foreground window.</summary>
    public const uint Foreground = NativeConstants.EVENT_SYSTEM_FOREGROUND;

    /// <summary>An object was created.</summary>
    public const uint ObjectCreate = NativeConstants.EVENT_OBJECT_CREATE;

    /// <summary>An object was destroyed.</summary>
    public const uint ObjectDestroy = NativeConstants.EVENT_OBJECT_DESTROY;

    /// <summary>An object was shown.</summary>
    public const uint ObjectShow = NativeConstants.EVENT_OBJECT_SHOW;

    /// <summary>An object was hidden.</summary>
    public const uint ObjectHide = NativeConstants.EVENT_OBJECT_HIDE;

    /// <summary>An object's name changed.</summary>
    public const uint NameChange = NativeConstants.EVENT_OBJECT_NAMECHANGE;

    /// <summary>A window was minimized.</summary>
    public const uint MinimizeStart = NativeConstants.EVENT_SYSTEM_MINIMIZESTART;

    /// <summary>A window was restored from minimized state.</summary>
    public const uint MinimizeEnd = NativeConstants.EVENT_SYSTEM_MINIMIZEEND;
}
