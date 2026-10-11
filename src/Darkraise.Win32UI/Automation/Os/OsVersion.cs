using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Automation.Os;

/// <summary>
/// Provides information about the current operating system version.
/// Pure BCL implementation — no P/Invoke required.
/// </summary>
public static class OsVersion
{
    static readonly Version _version = Environment.OSVersion.Version;

    /// <summary>Gets the major version number.</summary>
    public static int Major => _version.Major;

    /// <summary>Gets the minor version number.</summary>
    public static int Minor => _version.Minor;

    /// <summary>Gets the build number.</summary>
    public static int Build => _version.Build;

    /// <summary>Returns true if running on Windows.</summary>
    public static bool IsWindows => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

    /// <summary>Windows 10 (build 10240) or later.</summary>
    public static bool MinWin10 => IsWindows && _version.Build >= 10240;

    /// <summary>Windows 10 1607 (build 14393) or later.</summary>
    public static bool MinWin10V1607 => IsWindows && _version.Build >= 14393;

    /// <summary>Windows 10 1809 (build 17763) or later.</summary>
    public static bool MinWin10V1809 => IsWindows && _version.Build >= 17763;

    /// <summary>Windows 10 1903 (build 18362) or later.</summary>
    public static bool MinWin10V1903 => IsWindows && _version.Build >= 18362;

    /// <summary>Windows 11 (build 22000) or later.</summary>
    public static bool MinWin11 => IsWindows && _version.Build >= 22000;

    /// <summary>Windows 11 22H2 (build 22621) or later.</summary>
    public static bool MinWin11V22H2 => IsWindows && _version.Build >= 22621;

    /// <summary>Windows 11 23H2 (build 22631) or later.</summary>
    public static bool MinWin11V23H2 => IsWindows && _version.Build >= 22631;

    /// <summary>Windows 11 24H2 (build 26100) or later.</summary>
    public static bool MinWin11V24H2 => IsWindows && _version.Build >= 26100;

    /// <summary>True if the current process is running as ARM64.</summary>
    public static bool IsArm64Process => RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

    /// <summary>True if the operating system is ARM64.</summary>
    public static bool IsArm64OS => RuntimeInformation.OSArchitecture == Architecture.Arm64;

    /// <summary>Gets a human-readable OS description string.</summary>
    public static string Description => RuntimeInformation.OSDescription;
}
