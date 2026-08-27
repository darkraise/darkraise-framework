namespace Darkraise.Win32UIGuiVerify.Checks;

using Darkraise.Win32UI.Controls;

internal static class ApplicationLifetimeCheck
{
    public static void CloseRoot(Window rootWindow) => rootWindow.Close();
}
