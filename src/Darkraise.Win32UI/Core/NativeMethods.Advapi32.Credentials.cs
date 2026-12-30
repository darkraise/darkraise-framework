using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Core;

internal static partial class NativeMethods
{
    // Credential Manager - advapi32.dll

    /// <summary>
    /// Reads one credential. <paramref name="Credential"/> then points to a <see cref="CREDENTIALW"/> in memory that
    /// <see cref="CredFree"/> gives back, its strings and its secret included.
    /// </summary>
    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CredReadW(string TargetName, uint Type, uint Flags, out nint Credential);

    /// <summary>Writes one credential, over the one of the same name and type where there is one.</summary>
    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CredWriteW(in CREDENTIALW Credential, uint Flags);

    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CredDeleteW(string TargetName, uint Type, uint Flags);

    /// <summary>
    /// Reads the credentials whose names match <paramref name="Filter"/>, a prefix and <c>*</c>, or all of them when it is null.
    /// <paramref name="Credentials"/> then points to <paramref name="Count"/> pointers to <see cref="CREDENTIALW"/>;
    /// <see cref="CredFree"/> takes this one pointer and frees everything. No match is <see cref="ERROR_NOT_FOUND"/>.
    /// </summary>
    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CredEnumerateW(string? Filter, uint Flags, out uint Count, out nint Credentials);

    [LibraryImport("advapi32.dll")]
    internal static partial void CredFree(nint Buffer);

    // CREDENTIALW.Type
    internal const uint CRED_TYPE_GENERIC = 1;

    // CREDENTIALW.Persist: until the user logs off, or on this computer until it is deleted
    internal const uint CRED_PERSIST_SESSION = 1;
    internal const uint CRED_PERSIST_LOCAL_MACHINE = 2;

    internal const int ERROR_NOT_FOUND = 1168;

    // The logon session has no credential set, as one over the network has none
    internal const int ERROR_NO_SUCH_LOGON_SESSION = 1312;

    /// <summary>One entry of the Credential Manager.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct CREDENTIALW
    {
        public uint Flags;
        public uint Type;
        public nint TargetName;
        public nint Comment;

        /// <summary>
        /// The low half of a <c>FILETIME</c>, which Windows sets on a write. Its halves are fields of their own, because a 64-bit
        /// field would be aligned as one, and the struct longer than Windows' in a 32-bit process.
        /// </summary>
        public uint LastWrittenLow;

        public uint LastWrittenHigh;

        /// <summary>The length of the secret in bytes, 2,560 at most.</summary>
        public uint CredentialBlobSize;

        public nint CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public nint Attributes;
        public nint TargetAlias;
        public nint UserName;
    }
}
