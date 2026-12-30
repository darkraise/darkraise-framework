using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Core;

internal static partial class NativeMethods
{
    // Named shared memory - kernel32.dll

    /// <summary>
    /// Makes a mapping, or opens the one that has the name already: then the call succeeds as well, and the last error is
    /// <see cref="ERROR_ALREADY_EXISTS"/>. 0 when it failed. <paramref name="hFile"/> is <see cref="INVALID_HANDLE_VALUE"/> for
    /// memory without a file.
    /// </summary>
    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint CreateFileMappingW(
        nint hFile,
        nint lpFileMappingAttributes,
        uint flProtect,
        uint dwMaximumSizeHigh,
        uint dwMaximumSizeLow,
        string lpName
    );

    /// <summary>The address of the view, or 0 when it failed.</summary>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial nint MapViewOfFile(
        nint hFileMappingObject,
        uint dwDesiredAccess,
        uint dwFileOffsetHigh,
        uint dwFileOffsetLow,
        nuint dwNumberOfBytesToMap
    );

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnmapViewOfFile(nint lpBaseAddress);

    // MapViewOfFile access: to read and to write
    internal const uint FILE_MAP_WRITE = 0x0002;

    internal const int ERROR_ALREADY_EXISTS = 183;
}
