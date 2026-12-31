using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Automation.Input;

// The keyboard messages waiting for the calling thread. Windows gives each to the window that has the focus when it is taken
// from the queue, not when the key was pressed, so a dialog would get those from before it opened.
internal static class KeyMessages
{
    private const uint First = 0x0100;
    private const uint Last = 0x0109;

    // Gives them to the window that has the focus now, as the message loop does; false when there were none.
    internal static bool Deliver()
    {
        bool any = false;
        while (NativeMethods.PeekMessageW(out var message, 0, First, Last, NativeConstants.PM_REMOVE))
        {
            // The request to quit comes whatever messages are asked for: it is left to the next message loop.
            if (message.message == NativeConstants.WM_QUIT)
            {
                MessageLoop.Exit((int)message.wParam);
                return false;
            }
            any = true;
            MessageLoop.HandleMessageInline(in message);
        }
        return any;
    }
}
