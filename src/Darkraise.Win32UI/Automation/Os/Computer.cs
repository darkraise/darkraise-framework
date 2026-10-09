using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Darkraise.Win32UI.Automation.Interop;

namespace Darkraise.Win32UI.Automation.Os;

/// <summary>
/// Computer power management and system info utilities.
/// </summary>
[SupportedOSPlatform("windows")]
public static class Computer
{
    /// <summary>Gets the current user name.</summary>
    public static string UserName => Environment.UserName;

    /// <summary>Gets the machine name.</summary>
    public static string MachineName => Environment.MachineName;

    /// <summary>Gets the number of logical processors.</summary>
    public static int ProcessorCount => Environment.ProcessorCount;

    /// <summary>Returns true if the OS is 64-bit.</summary>
    public static bool Is64BitOs => Environment.Is64BitOperatingSystem;

    /// <summary>Gets the system uptime in milliseconds.</summary>
    public static long TickCount => Environment.TickCount64;

    /// <summary>Returns true if the system is running on battery power.</summary>
    public static bool IsOnBattery
    {
        get
        {
            if (!NativeMethods.GetSystemPowerStatus(out var status))
                return false;
            return status.ACLineStatus == 0; // 0 = offline (battery)
        }
    }

    /// <summary>Shuts down the computer.</summary>
    /// <param name="force">If true, forces all applications to close.</param>
    public static void Shutdown(bool force = false)
    {
        EnableShutdownPrivilege();
        uint flags = NativeMethods.EWX_SHUTDOWN | NativeMethods.EWX_POWEROFF;
        if (force)
            flags |= NativeMethods.EWX_FORCE;
        NativeMethods.ExitWindowsEx(flags, 0);
    }

    /// <summary>Restarts the computer.</summary>
    /// <param name="force">If true, forces all applications to close.</param>
    public static void Restart(bool force = false)
    {
        EnableShutdownPrivilege();
        uint flags = NativeMethods.EWX_REBOOT;
        if (force)
            flags |= NativeMethods.EWX_FORCE;
        NativeMethods.ExitWindowsEx(flags, 0);
    }

    /// <summary>Logs off the current user.</summary>
    /// <param name="force">If true, forces all applications to close.</param>
    public static void LogOff(bool force = false)
    {
        uint flags = NativeMethods.EWX_LOGOFF;
        if (force)
            flags |= NativeMethods.EWX_FORCE;
        NativeMethods.ExitWindowsEx(flags, 0);
    }

    /// <summary>Puts the computer into sleep mode.</summary>
    public static void Sleep() => NativeMethods.SetSuspendState(false, false, false);

    /// <summary>Puts the computer into hibernation mode.</summary>
    public static void Hibernate() => NativeMethods.SetSuspendState(true, false, false);

    /// <summary>Locks the workstation.</summary>
    public static void Lock() => NativeMethods.LockWorkStation();

    /// <summary>Turns off the monitor.</summary>
    public static void ScreenOff() =>
        NativeMethods.SendMessageW(
            NativeMethods.HWND_BROADCAST,
            (uint)NativeMethods.WM_SYSCOMMAND,
            NativeMethods.SC_MONITORPOWER,
            2
        );

    /// <summary>Turns on the monitor.</summary>
    public static void ScreenOn() =>
        NativeMethods.SendMessageW(
            NativeMethods.HWND_BROADCAST,
            (uint)NativeMethods.WM_SYSCOMMAND,
            NativeMethods.SC_MONITORPOWER,
            -1
        );

    static void EnableShutdownPrivilege()
    {
        if (
            !NativeMethods.OpenProcessToken(
                NativeMethods.GetCurrentProcess(),
                NativeMethods.TOKEN_ADJUST_PRIVILEGES | NativeMethods.TOKEN_QUERY,
                out var tokenHandle
            )
        )
            return;

        try
        {
            if (!NativeMethods.LookupPrivilegeValueW(null, NativeMethods.SE_SHUTDOWN_NAME, out var luid))
                return;

            var tp = new TOKEN_PRIVILEGES
            {
                PrivilegeCount = 1,
                Privileges = new LUID_AND_ATTRIBUTES { Luid = luid, Attributes = NativeMethods.SE_PRIVILEGE_ENABLED },
            };

            NativeMethods.AdjustTokenPrivileges(tokenHandle, false, ref tp, 0, nint.Zero, nint.Zero);
        }
        finally
        {
            NativeMethods.CloseHandle(tokenHandle);
        }
    }
}
