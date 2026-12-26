using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Core;

internal static partial class NativeMethods
{
    // Data for a window of another program - user32.dll
    internal const uint WM_COPYDATA = 0x004A;

    // SendMessageTimeoutW: do not wait on when the receiving window or its thread ends meanwhile
    internal const uint SMTO_ERRORONEXIT = 0x0020;

    // SendMessageTimeoutW: the time is over
    internal const int ERROR_TIMEOUT = 1460;

    /// <summary>
    /// What <c>WM_COPYDATA</c> carries: <c>lParam</c> points to it, and Windows copies the bytes for the receiver.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct COPYDATASTRUCT
    {
        /// <summary>A number that sender and receiver agree on.</summary>
        public nuint dwData;

        /// <summary>The length of the data in bytes.</summary>
        public uint cbData;

        public nint lpData;
    }
}
