using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Automation.Interop;

internal static partial class NativeMethods
{
    [DllImport("shell32.dll")]
    internal static extern int SHGetKnownFolderPath(ref Guid rfid, uint dwFlags, nint hToken, out nint ppszPath);
}

internal static class KnownFolderIds
{
    public static Guid Downloads = new("374DE290-123F-4565-9164-39C4925E467B");
}
