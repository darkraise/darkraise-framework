namespace Darkraise.Win32UI.Automation;

/// <summary>
/// Thread-local ambient options for automation operations.
/// </summary>
public static class AutomationSettings
{
    static readonly AsyncLocal<MouseOptions> _mouseOptions = new();
    static readonly AsyncLocal<KeyboardOptions> _keyboardOptions = new();
    static readonly AsyncLocal<WaitOptions> _waitOptions = new();

    /// <summary>Mouse behavior options for the current async context.</summary>
    public static MouseOptions Mouse
    {
        get => _mouseOptions.Value ??= new MouseOptions();
        set => _mouseOptions.Value = value;
    }

    /// <summary>Keyboard behavior options for the current async context.</summary>
    public static KeyboardOptions Keyboard
    {
        get => _keyboardOptions.Value ??= new KeyboardOptions();
        set => _keyboardOptions.Value = value;
    }

    /// <summary>Wait behavior options for the current async context.</summary>
    public static WaitOptions Wait
    {
        get => _waitOptions.Value ??= new WaitOptions();
        set => _waitOptions.Value = value;
    }

    /// <summary>
    /// Refuses every real mouse, keyboard and foreground injection for the rest of the process: such calls on
    /// <see cref="Input.Mouse"/>, <see cref="Input.Keyboard"/> and <see cref="Windows.WindowHandle.Activate()"/> or
    /// <see cref="Windows.WindowHandle.SetForeground"/> throw <see cref="InvalidOperationException"/> with
    /// <paramref name="message"/>. Reading the cursor or key state stays allowed. It cannot be undone.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="message"/> is null or empty.</exception>
    public static void RefuseRealInput(string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        RealInputRefusal = message;
    }

    /// <summary>The refusal message while real input is refused, else null. Process-wide, not per context.</summary>
    internal static string? RealInputRefusal { get; set; }

    /// <summary>
    /// Makes a call that sends real mouse or keyboard input throw <see cref="Input.InputBlockedException"/> when Windows
    /// does not take all of it, as on a locked desktop; false, the default, loses that input silently. Autotext triggers
    /// report it to <see cref="AutomationFaults"/> instead of throwing. Process-wide, not per context, so
    /// <see cref="Reset"/> leaves it as it is.
    /// </summary>
    /// <remarks>
    /// It goes by the count that Windows answers, so input counted as taken and dropped later is not noticed.
    /// </remarks>
    public static bool ThrowOnBlockedInput { get; set; }

    /// <summary>Reset all options to defaults for the current context.</summary>
    public static void Reset()
    {
        _mouseOptions.Value = new MouseOptions();
        _keyboardOptions.Value = new KeyboardOptions();
        _waitOptions.Value = new WaitOptions();
    }
}

/// <summary>
/// Options controlling mouse behavior.
/// </summary>
public sealed class MouseOptions
{
    /// <summary>Delay in ms after each click (down+up). Default 20.</summary>
    public int ClickSpeed { get; set; } = 20;

    /// <summary>Duration in ms for smooth mouse movement. 0 = instant. Default 0.</summary>
    public int MoveSpeed { get; set; }

    /// <summary>Delay in ms between mouse down and up. Default 2.</summary>
    public int ClickHoldTime { get; set; } = 2;

    /// <summary>If true, ignores minor errors. Default false.</summary>
    public bool Relaxed { get; set; }
}

/// <summary>
/// Options controlling keyboard behavior.
/// </summary>
public sealed class KeyboardOptions
{
    /// <summary>Delay in ms between key down and up. Default 2.</summary>
    public int KeySpeed { get; set; } = 2;

    /// <summary>Delay in ms between characters when sending text. Default 0.</summary>
    public int TextSpeed { get; set; }

    /// <summary>Method for sending text. Default SendInput.</summary>
    public TextSendMethod TextSendMethod { get; set; } = TextSendMethod.SendInput;

    /// <summary>
    /// Whether <see cref="Input.Clipboard.Copy"/> and <see cref="Input.Clipboard.Paste"/> put the text back that was on the
    /// clipboard before. Default true. Switched off, it does not cancel a restore that an earlier call left pending; the next
    /// call takes that over.
    /// </summary>
    public bool RestoreClipboard { get; set; } = true;
}

/// <summary>
/// Options controlling wait behavior.
/// </summary>
public sealed class WaitOptions
{
    /// <summary>Default timeout in seconds for wait operations. Default 30.</summary>
    public double DefaultTimeout { get; set; } = 30;

    /// <summary>Polling interval in ms for wait loops. Default 100.</summary>
    public int PollInterval { get; set; } = 100;
}

/// <summary>
/// Method for sending text via keyboard.
/// </summary>
public enum TextSendMethod
{
    /// <summary>Use SendInput API with Unicode characters.</summary>
    SendInput,

    /// <summary>Use clipboard paste (Ctrl+V).</summary>
    Paste,

    /// <summary>Use WM_CHAR messages.</summary>
    WmChar,
}
