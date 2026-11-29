namespace Darkraise.Win32UI.Application;

using Darkraise.Win32UI.Core;

/// <summary>
/// A hidden top-level window that hears Windows end the session. Message-only windows, which the dispatcher uses,
/// receive no <c>WM_QUERYENDSESSION</c> or <c>WM_ENDSESSION</c>, so the application keeps this one, never shown.
/// </summary>
internal sealed class SessionEndWindow(Action<bool> endSession) : NativeWindow
{
    private const uint WM_QUERYENDSESSION = 0x0011;
    private const uint WM_ENDSESSION = 0x0016;

    public void Create() =>
        CreateHandle(
            "DarkraiseSessionEnd",
            null,
            NativeConstants.WS_POPUP,
            NativeConstants.WS_EX_TOOLWINDOW,
            0,
            0,
            0,
            0,
            IntPtr.Zero
        );

    protected override IntPtr WndProc(uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_QUERYENDSESSION:
                return 1;
            case WM_ENDSESSION:
                // Windows may end the process as soon as this returns, so the handler runs before it does.
                endSession(wParam != IntPtr.Zero);
                return IntPtr.Zero;
            default:
                return base.WndProc(msg, wParam, lParam);
        }
    }
}
