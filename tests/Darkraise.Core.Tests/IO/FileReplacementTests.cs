using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Darkraise.IO;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.Tests.IO;

public sealed class FileReplacementTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("replacement").FullName;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_file_is_written_or_replaced(bool isThere)
    {
        string path = Path.Combine(_folder, "file");
        if (isThere)
            File.WriteAllText(path, "longer than the new one");

        FileReplacement.Write(path, stream => stream.Write("new"u8));

        Assert.Equal("new", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_failure_changes_nothing(bool isThere)
    {
        string path = Path.Combine(_folder, "file");
        if (isThere)
            File.WriteAllText(path, "old");

        Assert.Throws<IOException>(() =>
            FileReplacement.Write(
                path,
                stream =>
                {
                    stream.Write("new"u8);
                    throw new IOException();
                }
            )
        );

        Assert.Equal(isThere ? 1 : 0, Directory.GetFiles(_folder).Length);
        if (isThere)
            Assert.Equal("old", File.ReadAllText(path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_link_stays_and_the_file_keeps_who_may_read_it(bool isThere)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Links need a privilege there.");
        string target = Path.Combine(_folder, "target"),
            link = Path.Combine(_folder, "link");
        if (isThere)
        {
            File.WriteAllText(target, "old");
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        File.CreateSymbolicLink(link, "target");

        FileReplacement.Write(link, stream => stream.Write("new"u8));

        Assert.Equal("target", new FileInfo(link).LinkTarget);
        Assert.Equal("new", File.ReadAllText(target));
        if (isThere && !OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(target));
    }

    // Linux refuses it for the files of /proc, whoever asks, as it does for those of some mounted shares.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void A_mode_that_cannot_be_set_is_no_failure()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux has such files.");
        const UnixFileMode Mode = UnixFileMode.UserRead;
        using SafeFileHandle file = File.OpenHandle("/proc/self/comm", access: FileAccess.ReadWrite, share: FileShare.ReadWrite);
        UnixFileMode before = File.GetUnixFileMode(file);
        Assert.NotEqual(Mode, before);
        Assert.Throws<UnauthorizedAccessException>(() => File.SetUnixFileMode(file, Mode));

        FileReplacement.CopyMode(Mode, file);

        Assert.Equal(before, File.GetUnixFileMode(file));
    }

    [Fact]
    public void A_file_that_is_read_is_replaced_and_read_on()
    {
        string path = Path.Combine(_folder, "file");
        File.WriteAllText(path, "old");
        using IByteSource source = ByteSource.FromFile(path);

        FileReplacement.Write(path, stream => stream.Write("new"u8));

        byte[] read = new byte[3];
        source.ReadAt(0, read);
        Assert.Equal("old"u8.ToArray(), read);
        Assert.Equal("new", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(_folder));
    }

    // Linux allows 255 bytes, Windows and macOS as many letters.
    [Theory]
    [InlineData('a', 255)]
    [InlineData('\u044F', 127)]
    public void A_name_may_be_as_long_as_the_system_allows(char letter, int count)
    {
        string path = Path.Combine(_folder, new string(letter, count));

        FileReplacement.Write(path, stream => stream.Write("old"u8));
        FileReplacement.Write(path, stream => stream.Write("new"u8));

        Assert.Equal("new", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public void A_file_that_may_not_be_written_is_refused()
    {
        string path = Path.Combine(_folder, "file");
        File.WriteAllText(path, "old");
        new FileInfo(path).IsReadOnly = true;
        try
        {
            Assert.SkipWhen(MayWrite(path), "Nothing is refused to a privileged process.");

            Assert.Throws<UnauthorizedAccessException>(() => FileReplacement.Write(path, stream => stream.Write("new"u8)));

            Assert.Equal("old", File.ReadAllText(path));
            Assert.Single(Directory.GetFiles(_folder));
        }
        finally
        {
            new FileInfo(path).IsReadOnly = false;
        }
    }

    [Fact]
    public async Task A_pipe_is_written_to_and_stays()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Pipes have no place in a folder there.");
        string path = Path.Combine(_folder, "pipe");
        using (Process made = Process.Start("mkfifo", [path]))
            await made.WaitForExitAsync(TestContext.Current.CancellationToken);
        Task<byte[]> reading = Task.Run(() => File.ReadAllBytes(path), TestContext.Current.CancellationToken);

        Task writing = Task.Run(
            () => FileReplacement.Write(path, stream => stream.Write("new"u8)),
            TestContext.Current.CancellationToken
        );

        await writing.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.Equal("new"u8.ToArray(), await reading.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
        Assert.Equal([path], Directory.GetFiles(_folder));
    }

    // As /dev/stdout is, where the output goes to a file.
    [Fact]
    public void A_file_that_has_no_name_any_more_is_written_to()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Open files are in a folder of the system there.");
        string path = Path.Combine(_folder, "file");
        File.WriteAllText(path, "longer than the new one");
        using var open = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        File.Delete(path);

        FileReplacement.Write($"/proc/self/fd/{open.SafeFileHandle.DangerousGetHandle()}", stream => stream.Write("new"u8));

        using var reader = new StreamReader(open);
        Assert.Equal("new", reader.ReadToEnd());
        Assert.Empty(Directory.GetFiles(_folder));
    }

    private static bool MayWrite(string path)
    {
        try
        {
            File.OpenWrite(path).Dispose();
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    [Fact]
    public void A_file_for_a_few_stays_for_them_on_Windows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Access lists are of Windows.");
        if (!OperatingSystem.IsWindows())
            return;
        string path = Path.Combine(_folder, "file");
        File.WriteAllText(path, "old");
        var file = new FileInfo(path);
        FileSecurity security = file.GetAccessControl();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        using (var user = WindowsIdentity.GetCurrent())
            security.AddAccessRule(new FileSystemAccessRule(user.User!, FileSystemRights.FullControl, AccessControlType.Allow));
        file.SetAccessControl(security);
        string expected = Rules(path);

        string whileWritten = "";
        FileReplacement.Write(
            path,
            stream =>
            {
                if (OperatingSystem.IsWindows())
                    whileWritten = Rules(Directory.GetFiles(_folder).Single(name => name != path));
                stream.Write("new"u8);
            }
        );

        Assert.Equal(expected, whileWritten);
        Assert.Equal(expected, Rules(path));
        Assert.Equal("new", File.ReadAllText(path));
    }

    [SupportedOSPlatform("windows")]
    private static string Rules(string path) =>
        string.Join(
            '\n',
            new FileInfo(path)
                .GetAccessControl(AccessControlSections.Access)
                .GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>()
                .Select(rule => $"{rule.IdentityReference} {rule.AccessControlType} {rule.FileSystemRights}")
        );

    public void Dispose() => Directory.Delete(_folder, true);
}
