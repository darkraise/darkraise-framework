namespace Darkraise.Win32UI.Automation.Screen;

/// <summary>
/// Capture method selection for screen/window capture.
/// </summary>
public enum CaptureOptions
{
    /// <summary>Default capture using BitBlt from screen DC.</summary>
    Default,

    /// <summary>Capture using the window's own DC (works for some DX windows).</summary>
    WindowDC,

    /// <summary>Capture using PrintWindow API (works for off-screen and some special windows).</summary>
    PrintWindow,
}
