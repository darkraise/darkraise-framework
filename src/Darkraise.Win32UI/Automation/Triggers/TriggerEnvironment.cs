using Darkraise.Win32UI.Automation.Interop;

namespace Darkraise.Win32UI.Automation.Triggers;

/// <summary>A WinEvent as <see cref="TriggerManager"/> reads it.</summary>
internal delegate void WinEventCallback(uint eventType, nint hwnd, int idObject, int idChild);

/// <summary>The operating-system services a <see cref="TriggerManager"/> uses, replaceable in tests.</summary>
internal sealed class TriggerEnvironment
{
    public static TriggerEnvironment Default { get; } = new();

    public Func<Func<KeyboardHookData, bool>, IDisposable> KeyboardHook { get; init; } = LowLevelHook.SetKeyboardHook;

    public Func<Func<MouseHookData, bool>, IDisposable> MouseHook { get; init; } = LowLevelHook.SetMouseHook;

    public Func<WinEventCallback, IDisposable> WinEventHook { get; init; } =
        callback =>
            global::Darkraise.Win32UI.Automation.Triggers.WinEventHook.Hook(
                NativeConstants.EVENT_SYSTEM_FOREGROUND,
                NativeConstants.EVENT_OBJECT_NAMECHANGE,
                info => callback(info.EventType, info.Hwnd, info.ObjectId, info.ChildId)
            );
}
