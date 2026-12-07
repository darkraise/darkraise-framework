using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Core;

internal static partial class NativeMethods
{
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static unsafe partial bool GetKeyboardState(byte* state);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static unsafe partial bool SetKeyboardState(byte* state);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetKeyboardLayout(uint thread);

    [LibraryImport("user32.dll")]
    internal static unsafe partial int ToUnicodeEx(
        uint key,
        uint scan,
        byte* state,
        char* text,
        int capacity,
        uint flags,
        IntPtr layout
    );
}
