using Darkraise.Imaging.Diagnostics;
using Darkraise.Imaging.Formats;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// AtomicFile on its own, below the save and export paths that FaultInjectionTests drives. Every call passes
// a fresh fault scope, so an injection armed here can only be consumed here.
[Collection("VerificationHooks")]
public sealed class AtomicFileTests
{
    private static readonly byte[] New = [9, 8, 7, 6, 5];

    private static string NewPath() => Path.Combine(Path.GetTempPath(), $"darkraise-imaging-atomic-{Guid.NewGuid():N}.bin");

    private static string NewScope() => Guid.NewGuid().ToString("N");

    private static string[] TempsOf(string path) =>
        Directory.GetFiles(Path.GetDirectoryName(path)!, $"{Path.GetFileName(path)}.tmp-*");

    private static void Arm(string scope, int nativeError) =>
        VerificationHooks.ResetForTests(
            new Dictionary<string, string?> { ["DARKRAISE_IMAGING_FAULT"] = $"save.temp-write@{scope}={nativeError}:1" }
        );

    private static void Disarm() => VerificationHooks.ResetForTests(new Dictionary<string, string?>());

    // ERROR_HANDLE_DISK_FULL (39): the second Windows code for a full disk, which the classifier adds.
    [Fact]
    public void Replace_OnInjectedHandleDiskFull_ThrowsDiskFull()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "39 is a Windows error code");
        string path = NewPath();
        string scope = NewScope();
        Arm(scope, 39);
        try
        {
            Assert.Throws<DiskFullException>(() => AtomicFile.Replace(path, New, AtomicWriteChannel.Save, scope));

            Assert.False(File.Exists(path));
            Assert.Empty(TempsOf(path));
        }
        finally
        {
            Disarm();
            File.Delete(path);
        }
    }
}
