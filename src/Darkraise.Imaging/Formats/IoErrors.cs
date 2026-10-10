namespace Darkraise.Imaging.Formats;

internal enum IoFailure
{
    Other,
    DiskFull,
    InUse,
}

internal enum IoPlatform
{
    Windows,
    Linux,
    Bsd,
}

// What an IOException means, per OS. Windows puts the Win32 error in the low 16 bits of an 0x8007xxxx
// HResult. On Unix .NET builds the IOException with the raw errno as its whole HResult, and FileShare.None is
// an flock whose conflict surfaces as EWOULDBLOCK (11 on Linux, 35 on macOS and the BSDs).
internal static class IoErrors
{
    private const int WindowsSharingViolation = 0x20;
    private const int WindowsLockViolation = 0x21;
    private const int WindowsHandleDiskFull = 0x27;
    private const int WindowsDiskFull = 0x70;
    private const int UnixNoSpace = 28;
    private const int LinuxWouldBlock = 11;
    private const int BsdWouldBlock = 35;

    public static IoPlatform Current { get; } =
        OperatingSystem.IsWindows() ? IoPlatform.Windows
        : OperatingSystem.IsLinux() || OperatingSystem.IsAndroid() ? IoPlatform.Linux
        : IoPlatform.Bsd;

    /// <summary>The native disk-full error of this OS, in the form a fault injection names it.</summary>
    public static int DiskFullError => Current == IoPlatform.Windows ? WindowsDiskFull : UnixNoSpace;

    public static IoFailure Classify(IOException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return Classify(exception.HResult, Current);
    }

    public static IoFailure Classify(int hResult, IoPlatform platform)
    {
        if (platform == IoPlatform.Windows)
        {
            return (hResult & 0xFFFF) switch
            {
                WindowsDiskFull or WindowsHandleDiskFull => IoFailure.DiskFull,
                WindowsSharingViolation or WindowsLockViolation => IoFailure.InUse,
                _ => IoFailure.Other,
            };
        }
        if (hResult == UnixNoSpace)
            return IoFailure.DiskFull;
        int wouldBlock = platform == IoPlatform.Linux ? LinuxWouldBlock : BsdWouldBlock;
        return hResult == wouldBlock ? IoFailure.InUse : IoFailure.Other;
    }

    /// <summary>The HResult this OS gives an IOException for <paramref name="nativeError"/>.</summary>
    public static int ToHResult(int nativeError) => ToHResult(nativeError, Current);

    public static int ToHResult(int nativeError, IoPlatform platform) =>
        platform == IoPlatform.Windows ? unchecked((int)(0x80070000u | ((uint)nativeError & 0xFFFFu))) : nativeError;
}
