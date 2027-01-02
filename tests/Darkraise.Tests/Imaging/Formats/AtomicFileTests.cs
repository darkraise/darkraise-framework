using Darkraise.Imaging.Diagnostics;
using Darkraise.Imaging.Formats;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// AtomicFile on its own, below the save and export paths that FaultInjectionTests drives. Every call passes
// a fresh fault scope, so an injection armed here can only be consumed here.
[Collection("VerificationHooks")]
public sealed class AtomicFileTests
{
    private static readonly byte[] Old = [1, 2, 3, 4];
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

    [Fact]
    public void Replace_WithNoDestination_CreatesTheFile()
    {
        string path = NewPath();
        try
        {
            AtomicFile.Replace(path, New, AtomicWriteChannel.Save, NewScope());

            Assert.Equal(New, File.ReadAllBytes(path));
            Assert.Empty(TempsOf(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Replace_OverAnExistingFile_SwapsTheBytes()
    {
        string path = NewPath();
        File.WriteAllBytes(path, Old);
        try
        {
            AtomicFile.Replace(path, New, AtomicWriteChannel.Save, NewScope());

            Assert.Equal(New, File.ReadAllBytes(path));
            Assert.Empty(TempsOf(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Replace_KeepsTheModeOfTheFile_FromTheFirstByteOn()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "File.Replace keeps the access list there");
        if (OperatingSystem.IsWindows())
            return;
        const UnixFileMode Mine = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        string path = NewPath();
        File.WriteAllBytes(path, Old);
        File.SetUnixFileMode(path, Mine);
        try
        {
            UnixFileMode whileWritten = default;
            AtomicFile.Replace(
                path,
                file =>
                {
                    if (!OperatingSystem.IsWindows())
                        whileWritten = File.GetUnixFileMode(TempsOf(path).Single());
                    file.Write(New);
                },
                AtomicWriteChannel.Save,
                NewScope()
            );

            Assert.Equal((Mine, Mine), (whileWritten, File.GetUnixFileMode(path)));
            Assert.Equal(New, File.ReadAllBytes(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Replace_TakesANameAsLongAsTheSystemAllows()
    {
        string folder = Directory.CreateTempSubdirectory("darkraise-imaging-atomic-").FullName;
        string path = Path.Combine(folder, new string('\u044F', 127));
        try
        {
            AtomicFile.Replace(path, New, AtomicWriteChannel.Save, NewScope());

            Assert.Equal([path], Directory.GetFiles(folder));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Replace_OnInjectedDiskFull_ThrowsDiskFull_AndLeavesTheOldFile()
    {
        string path = NewPath();
        string scope = NewScope();
        File.WriteAllBytes(path, Old);
        Arm(scope, IoErrors.DiskFullError);
        try
        {
            Assert.Throws<DiskFullException>(() => AtomicFile.Replace(path, New, AtomicWriteChannel.Save, scope));

            Assert.Equal(Old, File.ReadAllBytes(path));
            Assert.Empty(TempsOf(path));
        }
        finally
        {
            Disarm();
            File.Delete(path);
        }
    }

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

    [Fact]
    public void Replace_OverAFileHeldExclusively_ThrowsFileInUse_AndLeavesIt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "a Unix rename ignores the advisory lock on its destination");
        string path = NewPath();
        File.WriteAllBytes(path, Old);
        try
        {
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.Throws<FileInUseException>(() => AtomicFile.Replace(path, New, AtomicWriteChannel.Save, NewScope()));

            Assert.Equal(Old, File.ReadAllBytes(path));
            Assert.Empty(TempsOf(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Replace_WithAWriter_WritesTheFile_AndAFailingWriterLeavesTheOldOne()
    {
        string path = NewPath();
        File.WriteAllBytes(path, Old);
        try
        {
            Assert.Throws<InvalidOperationException>(() =>
                AtomicFile.Replace(
                    path,
                    file =>
                    {
                        file.Write(New);
                        throw new InvalidOperationException("halfway");
                    },
                    AtomicWriteChannel.Save,
                    NewScope()
                )
            );
            Assert.Equal(Old, File.ReadAllBytes(path));
            Assert.Empty(TempsOf(path));

            AtomicFile.Replace(path, file => file.Write(New), AtomicWriteChannel.Save, NewScope());

            Assert.Equal(New, File.ReadAllBytes(path));
            Assert.Empty(TempsOf(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
