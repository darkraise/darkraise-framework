using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Core;

internal static partial class NativeMethods
{
    [LibraryImport("imm32.dll")]
    internal static partial IntPtr ImmGetContext(IntPtr window);

    [LibraryImport("imm32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ImmReleaseContext(IntPtr window, IntPtr context);

    [LibraryImport("imm32.dll")]
    internal static unsafe partial int ImmGetCompositionStringW(IntPtr context, uint index, void* buffer, uint bytes);

    [LibraryImport("imm32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ImmNotifyIME(IntPtr context, uint action, uint index, uint value);

    [LibraryImport("imm32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ImmSetCompositionWindow(IntPtr context, in COMPOSITIONFORM form);

    [LibraryImport("imm32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ImmSetCandidateWindow(IntPtr context, in CANDIDATEFORM form);
}

[StructLayout(LayoutKind.Sequential)]
internal struct COMPOSITIONFORM
{
    internal uint style;
    internal POINT position;
    internal RECT area;
}

[StructLayout(LayoutKind.Sequential)]
internal struct CANDIDATEFORM
{
    internal uint index,
        style;
    internal POINT position;
    internal RECT area;
}
