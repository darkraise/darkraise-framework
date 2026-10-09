using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Darkraise.Win32UI.Automation.Interop;
using Microsoft.Win32;

namespace Darkraise.Win32UI.Automation.Os;

/// <summary>
/// Provides information about the current process's UAC elevation and integrity level.
/// </summary>
[SupportedOSPlatform("windows")]
public static class UacInfo
{
    /// <summary>Returns true if the current user is a member of the Administrators group.</summary>
    public static bool IsAdmin
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    /// <summary>Returns true if the current process token is elevated.</summary>
    public static bool IsElevated
    {
        get
        {
            if (!NativeMethods.OpenProcessToken(NativeMethods.GetCurrentProcess(), NativeMethods.TOKEN_QUERY, out var token))
                return false;

            try
            {
                return GetTokenDword(token, NativeMethods.TokenElevation) != 0;
            }
            finally
            {
                NativeMethods.CloseHandle(token);
            }
        }
    }

    /// <summary>Gets the integrity level of the current process.</summary>
    public static IntegrityLevel IntegrityLevel
    {
        get
        {
            if (!NativeMethods.OpenProcessToken(NativeMethods.GetCurrentProcess(), NativeMethods.TOKEN_QUERY, out var token))
                return IntegrityLevel.Medium;

            try
            {
                // Get required buffer size
                NativeMethods.GetTokenInformation(token, NativeMethods.TokenIntegrityLevel, nint.Zero, 0, out var needed);
                if (needed == 0)
                    return IntegrityLevel.Medium;

                var buffer = Marshal.AllocHGlobal((int)needed);
                try
                {
                    if (!NativeMethods.GetTokenInformation(token, NativeMethods.TokenIntegrityLevel, buffer, needed, out _))
                        return IntegrityLevel.Medium;

                    var label = Marshal.PtrToStructure<TOKEN_MANDATORY_LABEL>(buffer);
                    var pSid = label.Label.Sid;
                    if (pSid == nint.Zero)
                        return IntegrityLevel.Medium;

                    // The last sub-authority of the SID is the integrity level RID
                    var subAuthorityCount = Marshal.ReadByte(pSid, 1); // Second byte of SID is SubAuthorityCount
                    if (subAuthorityCount == 0)
                        return IntegrityLevel.Medium;

                    // Sub-authorities start at offset 8 in a SID structure
                    var rid = Marshal.ReadInt32(pSid, 8 + (subAuthorityCount - 1) * 4);

                    return rid switch
                    {
                        < NativeMethods.SECURITY_MANDATORY_LOW_RID => IntegrityLevel.Untrusted,
                        < NativeMethods.SECURITY_MANDATORY_MEDIUM_RID => IntegrityLevel.Low,
                        < NativeMethods.SECURITY_MANDATORY_MEDIUM_PLUS_RID => IntegrityLevel.Medium,
                        < NativeMethods.SECURITY_MANDATORY_HIGH_RID => IntegrityLevel.MediumPlus,
                        < NativeMethods.SECURITY_MANDATORY_SYSTEM_RID => IntegrityLevel.High,
                        < NativeMethods.SECURITY_MANDATORY_PROTECTED_PROCESS_RID => IntegrityLevel.System,
                        _ => IntegrityLevel.Protected,
                    };
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            finally
            {
                NativeMethods.CloseHandle(token);
            }
        }
    }

    /// <summary>Returns true if User Account Control is enabled on this system.</summary>
    public static bool IsUacEnabled
    {
        get
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System");
                if (key?.GetValue("EnableLUA") is int val)
                    return val != 0;
                return true; // default is enabled
            }
            catch
            {
                return true;
            }
        }
    }

    /// <summary>Returns true if the current process has UIAccess privileges.</summary>
    public static bool IsUIAccess
    {
        get
        {
            if (!NativeMethods.OpenProcessToken(NativeMethods.GetCurrentProcess(), NativeMethods.TOKEN_QUERY, out var token))
                return false;

            try
            {
                return GetTokenDword(token, NativeMethods.TokenUIAccess) != 0;
            }
            finally
            {
                NativeMethods.CloseHandle(token);
            }
        }
    }

    static uint GetTokenDword(nint token, int informationClass)
    {
        var buffer = Marshal.AllocHGlobal(4);
        try
        {
            if (!NativeMethods.GetTokenInformation(token, informationClass, buffer, 4, out _))
                return 0;
            return (uint)Marshal.ReadInt32(buffer);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}

/// <summary>Windows integrity level of a process token.</summary>
public enum IntegrityLevel
{
    /// <summary>Untrusted integrity level (lowest).</summary>
    Untrusted,

    /// <summary>Low integrity level (e.g. Internet Explorer protected mode).</summary>
    Low,

    /// <summary>Medium integrity level (standard user).</summary>
    Medium,

    /// <summary>Medium-plus integrity level.</summary>
    MediumPlus,

    /// <summary>High integrity level (administrator).</summary>
    High,

    /// <summary>System integrity level.</summary>
    System,

    /// <summary>Protected process integrity level (highest).</summary>
    Protected,
}
