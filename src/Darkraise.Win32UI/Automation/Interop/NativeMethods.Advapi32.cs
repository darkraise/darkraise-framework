using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Automation.Interop;

internal static partial class NativeMethods
{
    // Token information - advapi32.dll
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetTokenInformation(
        nint TokenHandle,
        int TokenInformationClass,
        nint TokenInformation,
        uint TokenInformationLength,
        out uint ReturnLength
    );

    // TokenInformationClass values
    internal const int TokenElevation = 20;
    internal const int TokenIntegrityLevel = 25;
    internal const int TokenUIAccess = 26;

    // Well-known integrity level RIDs
    internal const int SECURITY_MANDATORY_UNTRUSTED_RID = 0x0000;
    internal const int SECURITY_MANDATORY_LOW_RID = 0x1000;
    internal const int SECURITY_MANDATORY_MEDIUM_RID = 0x2000;
    internal const int SECURITY_MANDATORY_MEDIUM_PLUS_RID = 0x2100;
    internal const int SECURITY_MANDATORY_HIGH_RID = 0x3000;
    internal const int SECURITY_MANDATORY_SYSTEM_RID = 0x4000;
    internal const int SECURITY_MANDATORY_PROTECTED_PROCESS_RID = 0x5000;
}

[StructLayout(LayoutKind.Sequential)]
internal struct TOKEN_ELEVATION
{
    public uint TokenIsElevated;
}

[StructLayout(LayoutKind.Sequential)]
internal struct TOKEN_MANDATORY_LABEL
{
    public SID_AND_ATTRIBUTES Label;
}

[StructLayout(LayoutKind.Sequential)]
internal struct SID_AND_ATTRIBUTES
{
    public nint Sid;
    public uint Attributes;
}
