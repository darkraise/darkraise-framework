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

    /// <summary>
    /// The window as the desktop draws it, read off the graphics card (Windows Graphics Capture): for windows whose own print
    /// is black, as a game's can be, also while they are covered. Windows 10 version 1903 and later.
    /// </summary>
    /// <remarks>
    /// The first picture of a window starts a capture, which can take 100 ms; later pictures take a few. It stays open until
    /// the window closes, is minimized or hidden, gets another style or other borders, as when it is maximized or restored,
    /// or grows by more than 256 pixels, 60 seconds pass without a picture, or a fifth window is captured. A picture during
    /// or right after a resize takes about 100 ms more. Windows 10 draws a yellow border around the window meanwhile.
    /// </remarks>
    GraphicsCapture,
}
