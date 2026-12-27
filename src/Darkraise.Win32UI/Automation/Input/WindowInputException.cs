namespace Darkraise.Win32UI.Automation.Input;

/// <summary>Why <see cref="WindowInput"/> could not deliver input to a window.</summary>
public enum WindowInputFailure
{
    /// <summary>The window no longer exists.</summary>
    Destroyed,

    /// <summary>The window is minimized, so it has no client area to receive input.</summary>
    Minimized,

    /// <summary>The window's thread is not answering messages.</summary>
    NotResponding,

    /// <summary>Windows scales the window on its monitor, so client coordinates would land elsewhere.</summary>
    Scaled,

    /// <summary>A point lies outside the window's client area.</summary>
    OutsideClientArea,

    /// <summary>The window belongs to a process of higher integrity, which refuses posted messages.</summary>
    AccessDenied,

    /// <summary>A key combination was asked for while the foreground window belongs to the target window's thread.</summary>
    SameThreadCombination,

    /// <summary>The window did not take the keys of a combination in time.</summary>
    KeysNotTaken,

    /// <summary>The key state of the window's thread could not be put back after a combination.</summary>
    KeyStateNotRestored,

    /// <summary>The window, or a child window the input reaches, is laid out right to left.</summary>
    RightToLeft,

    /// <summary>
    /// The control inside the window that was to get the input no longer exists, though the window does. The input before it
    /// can have closed the control.
    /// </summary>
    ControlGone,
}

/// <summary>Thrown by <see cref="WindowInput"/> when input cannot be delivered to a window.</summary>
public sealed class WindowInputException(WindowInputFailure reason, string message) : InvalidOperationException(message)
{
    /// <summary>Why the input was not delivered.</summary>
    public WindowInputFailure Reason { get; } = reason;
}
