using Darkraise.Remote;
using Darkraise.Remote.Sftp;

namespace Darkraise.Tests.Remote.Sftp;

// Paths, and the plain types that an application can make itself.
public sealed class SftpPathTests
{
    private static readonly SftpAttributes None = new();

    [Theory]
    [InlineData("/a", "b", "/a/b")]
    [InlineData("/a/", "b", "/a/b")]
    [InlineData("/a//", "b", "/a/b")]
    [InlineData("/", "b", "/b")]
    [InlineData("//", "b", "/b")]
    [InlineData("a", "b", "a/b")]
    [InlineData(".", "b", "./b")]
    // An empty directory is the one the session started in, and never the root.
    [InlineData("", "b", "./b")]
    // Path.Combine would give "/b" and lose the directory.
    [InlineData("/a", "/b", "/a/b")]
    [InlineData("/a", "//b", "/a/b")]
    [InlineData("", "/b", "./b")]
    [InlineData("/a", "b/c/", "/a/b/c/")]
    [InlineData("/a", "..", "/a/..")]
    // A backslash and a colon are characters like any other.
    [InlineData(@"C:\a\", @"\b", @"C:\a\/\b")]
    [InlineData("/a", "C:b", "/a/C:b")]
    [InlineData("/a", "", "/a")]
    [InlineData("/a/", "/", "/a/")]
    [InlineData("/", "", "/")]
    [InlineData("", "", ".")]
    public void Combine_puts_the_name_behind_the_directory(string directory, string name, string expected) =>
        Assert.Equal(expected, SftpPath.Combine(directory, name));

    [Theory]
    [InlineData("/a/b", "b", "/a")]
    [InlineData("/a/b/", "b", "/a")]
    [InlineData("/a//b//", "b", "/a")]
    [InlineData("/a", "a", "/")]
    [InlineData("/a/", "a", "/")]
    [InlineData("//a", "a", "/")]
    [InlineData("a/b", "b", "a")]
    [InlineData("./a", "a", ".")]
    [InlineData("a", "a", null)]
    [InlineData("a/", "a", null)]
    [InlineData("/", "", null)]
    [InlineData("//", "", null)]
    [InlineData("", "", null)]
    [InlineData("..", "..", null)]
    [InlineData("/a/..", "..", "/a")]
    [InlineData(@"/a/b\c", @"b\c", "/a")]
    [InlineData("C:b", "C:b", null)]
    public void A_path_is_its_directory_and_its_name(string path, string name, string? directory)
    {
        Assert.Equal(name, SftpPath.GetFileName(path));
        Assert.Equal(directory, SftpPath.GetDirectoryName(path));
    }

    [Fact]
    public void A_null_path_is_refused()
    {
        Assert.Equal("directory", Assert.Throws<ArgumentNullException>(() => SftpPath.Combine(null!, "a")).ParamName);
        Assert.Equal("name", Assert.Throws<ArgumentNullException>(() => SftpPath.Combine("/", null!)).ParamName);
        Assert.Equal("path", Assert.Throws<ArgumentNullException>(() => SftpPath.GetFileName(null!)).ParamName);
        Assert.Equal("path", Assert.Throws<ArgumentNullException>(() => SftpPath.GetDirectoryName(null!)).ParamName);
    }

    [Fact]
    public void An_entry_knows_its_path()
    {
        var attributes = new SftpAttributes { Length = 3 };

        var entry = new SftpEntry("/a/", "b\\c", attributes, "-rw-r--r-- 1 root root 3 Jan 2 03:04 b\\c");

        Assert.Equal("b\\c", entry.Name);
        Assert.Equal("/a/b\\c", entry.Path);
        Assert.Same(attributes, entry.Attributes);
        Assert.Equal("-rw-r--r-- 1 root root 3 Jan 2 03:04 b\\c", entry.LongName);
        Assert.Equal("", new SftpEntry("", "b", None).LongName);
        Assert.Equal("./b", new SftpEntry("", "b", None).Path);
    }

    // A test of an application would otherwise feed it what no listing gives.
    [Fact]
    public void An_entry_that_no_listing_can_give_is_refused()
    {
        foreach (string name in new[] { "", "/", "a/b", "/a", "a/", "a\0b" })
        {
            Assert.Equal("name", Assert.Throws<ArgumentException>(() => new SftpEntry("/", name, None)).ParamName);
        }

        Assert.Equal("directory", Assert.Throws<ArgumentNullException>(() => new SftpEntry(null!, "a", None)).ParamName);
        Assert.Equal("name", Assert.Throws<ArgumentNullException>(() => new SftpEntry("/", null!, None)).ParamName);
        Assert.Equal("attributes", Assert.Throws<ArgumentNullException>(() => new SftpEntry("/", "a", null!)).ParamName);
        Assert.Equal("longName", Assert.Throws<ArgumentNullException>(() => new SftpEntry("/", "a", None, null!)).ParamName);
    }

    [Fact]
    public void Attributes_say_nothing_until_they_are_set_and_take_no_impossible_value()
    {
        Assert.Equal(SftpFileType.Unknown, None.Type);
        Assert.Null(None.Length);
        Assert.Null(None.UserId);
        Assert.Null(None.GroupId);
        Assert.Null(None.Permissions);
        Assert.Null(None.LastAccessTime);
        Assert.Null(None.LastWriteTime);
        Assert.Equal(new SftpAttributes { Length = 1 }, None with { Length = 1 });

        Assert.Equal("Length", Refused(() => new SftpAttributes { Length = -1 }));
        Assert.Equal("Type", Refused(() => new SftpAttributes { Type = (SftpFileType)(-1) }));
        Assert.Equal("Type", Refused(() => new SftpAttributes { Type = SftpFileType.Other + 1 }));
        Assert.Equal("Permissions", Refused(() => new SftpAttributes { Permissions = (UnixFileMode)0x1000 }));
        Assert.Equal("Permissions", Refused(() => new SftpAttributes { Permissions = (UnixFileMode)(-1) }));
        Assert.Equal((UnixFileMode)0xFFF, new SftpAttributes { Permissions = (UnixFileMode)0xFFF }.Permissions);
    }

    [Fact]
    public void A_volume_takes_no_negative_number()
    {
        Assert.Equal("TotalBytes", Refused(() => new SftpVolume { TotalBytes = -1 }));
        Assert.Equal("FreeBytes", Refused(() => new SftpVolume { FreeBytes = -1 }));
        Assert.Equal("AvailableBytes", Refused(() => new SftpVolume { AvailableBytes = -1 }));
        Assert.Equal("TotalFiles", Refused(() => new SftpVolume { TotalFiles = -1 }));
        Assert.Equal("AvailableFiles", Refused(() => new SftpVolume { AvailableFiles = -1 }));
        Assert.Equal("MaxNameLength", Refused(() => new SftpVolume { MaxNameLength = -1 }));
        Assert.Null(new SftpVolume { TotalFiles = null }.TotalFiles);
        Assert.Equal(0L, new SftpVolume { AvailableFiles = 0 }.AvailableFiles);
    }

    [Fact]
    public void Owner_names_are_copied_and_empty_at_first()
    {
        var users = new Dictionary<uint, string> { [0] = "root" };
        var names = new SftpOwnerNames { Users = users };

        users[1] = "daemon";

        KeyValuePair<uint, string> only = Assert.Single(names.Users);
        Assert.Equal(0u, only.Key);
        Assert.Equal("root", only.Value);
        Assert.Empty(names.Groups);
        Assert.Equal("Users", Assert.Throws<ArgumentNullException>(() => new SftpOwnerNames { Users = null! }).ParamName);
        Assert.Equal("Groups", Assert.Throws<ArgumentNullException>(() => new SftpOwnerNames { Groups = null! }).ParamName);
    }

    [Fact]
    public void A_refusal_is_a_remote_failure_that_no_retry_mends()
    {
        var endpoint = new RemoteEndpoint("example.org", 22);

        var refusal = new SftpException("m", SftpError.NoSuchFile, "/a", endpoint, @"gone\n");
        var own = new SftpException("m", (SftpError)99, null, null);

        RemoteException remote = Assert.IsAssignableFrom<RemoteException>(refusal);
        Assert.Equal("m", remote.Message);
        Assert.Equal(endpoint, remote.Endpoint);
        Assert.False(remote.IsTransient);
        Assert.Equal(SftpError.NoSuchFile, refusal.Reason);
        Assert.Equal("/a", refusal.Path);
        Assert.Equal(@"gone\n", refusal.ServerMessage);
        Assert.Equal((SftpError)99, own.Reason);
        Assert.Null(own.Path);
        Assert.Equal("", own.ServerMessage);
    }

    private static string? Refused(Func<object?> create) => Assert.Throws<ArgumentOutOfRangeException>(create).ParamName;
}
