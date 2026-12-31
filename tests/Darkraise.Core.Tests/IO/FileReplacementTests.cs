using Darkraise.IO;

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

    public void Dispose() => Directory.Delete(_folder, true);
}
