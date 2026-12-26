using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Core;

internal static partial class NativeMethods
{
    // Data protection - crypt32.dll

    /// <summary>
    /// Encrypts memory in place under a key that Windows makes anew at each start. <paramref name="cbDataIn"/> is a multiple of
    /// 16, else the call fails with error 87.
    /// </summary>
    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static unsafe partial bool CryptProtectMemory(byte* pDataIn, uint cbDataIn, uint dwFlags);

    // CryptProtectMemory: the key is the same for every process of the computer
    internal const uint CRYPTPROTECTMEMORY_CROSS_PROCESS = 0x01;
}
