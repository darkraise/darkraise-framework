using System.Globalization;
using Darkraise.Remote.Sftp;

namespace Darkraise.Tests.Remote.Behaviour;

[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public class SftpBrowsingTests : SftpBehaviourTests
{
    private const SftpExtensions ExtensionsOf89 =
        SftpExtensions.PosixRename
        | SftpExtensions.StatVfs
        | SftpExtensions.FStatVfs
        | SftpExtensions.HardLink
        | SftpExtensions.FSync
        | SftpExtensions.LSetStat
        | SftpExtensions.Limits
        | SftpExtensions.ExpandPath;

    // Those of OpenSSH since 9.1, which Dropbear has too: it runs the SFTP server of OpenSSH 9.2.
    private const SftpExtensions AllExtensions =
        ExtensionsOf89 | SftpExtensions.CopyData | SftpExtensions.HomeDirectory | SftpExtensions.UsersGroupsById;

    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.AllIds), MemberType = typeof(AnnouncedServers))]
    public async Task Knows_the_extensions_of_the_release(string server)
    {
        await using SftpClient client = await OpenAsync(server);

        Assert.Equal(server == "openssh-8.9" ? ExtensionsOf89 : AllExtensions, client.Extensions);
    }

    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.AllIds), MemberType = typeof(AnnouncedServers))]
    public async Task Lists_what_the_host_has(string server)
    {
        await using SftpClient client = await OpenAsync(server);
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        await AskHostAsync("printf hello > file; chmod 640 file; touch -d @1100000000 file; touch .hidden; mkdir folder");
        await AskHostAsync("ln -s file link; ln -s nowhere dangling; mkfifo pipe");

        List<SftpEntry> entries = await client.EnumerateAsync(RemoteFolder, cancellation).ToListAsync(cancellation);

        Dictionary<string, SftpEntry> named = entries.ToDictionary(entry => entry.Name);
        string[] names = [.. named.Keys.Order(StringComparer.Ordinal)];
        Assert.Equal([".hidden", "dangling", "file", "folder", "link", "pipe"], names);
        Assert.Equal(SftpFileType.Directory, named["folder"].Attributes.Type);
        Assert.Equal(SftpFileType.SymbolicLink, named["link"].Attributes.Type);
        Assert.Equal(SftpFileType.SymbolicLink, named["dangling"].Attributes.Type);
        Assert.Equal(SftpFileType.Other, named["pipe"].Attributes.Type);

        SftpEntry file = named["file"];
        Assert.Equal(RemotePath("file"), file.Path);
        Assert.EndsWith(" file", file.LongName, StringComparison.Ordinal);
        Assert.Equal(SftpFileType.File, file.Attributes.Type);
        Assert.Equal(5L, file.Attributes.Length);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead, file.Attributes.Permissions);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_100_000_000), file.Attributes.LastWriteTime);
    }

    // A server puts 100 names into one answer.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.AllIds), MemberType = typeof(AnnouncedServers))]
    public async Task Lists_a_folder_of_several_answers(string server)
    {
        await using SftpClient client = await OpenAsync(server);
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        await AskHostAsync("touch $(seq 250)");

        List<SftpEntry> entries = await client.EnumerateAsync(RemoteFolder, cancellation).ToListAsync(cancellation);

        int[] numbers = [.. entries.Select(entry => int.Parse(entry.Name, CultureInfo.InvariantCulture)).Order()];
        Assert.Equal([.. Enumerable.Range(1, 250)], numbers);
    }

    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.AllIds), MemberType = typeof(AnnouncedServers))]
    public async Task Opens_and_renames_a_file_whose_name_is_no_text(string server)
    {
        await using SftpClient client = await OpenAsync(server);
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        await AskHostAsync("printf hello > $'caf\\xe9'");

        SftpEntry entry = Assert.Single(await client.EnumerateAsync(RemoteFolder, cancellation).ToListAsync(cancellation));
        using var content = new MemoryStream();
        await client.DownloadFileAsync(entry.Path, content, cancellationToken: cancellation);
        await client.RenameAsync(entry.Path, RemotePath("th\uDCE9"), cancellationToken: cancellation);

        Assert.Equal("caf\uDCE9", entry.Name);
        Assert.Equal("hello"u8, content.ToArray());
        Assert.Equal("hello", await AskHostAsync("cat $'th\\xe9'"));
    }

    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.AllIds), MemberType = typeof(AnnouncedServers))]
    public async Task Says_what_is_not_there(string server)
    {
        await using SftpClient client = await OpenAsync(server);
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        string missing = RemotePath("missing");

        SftpException refused = await Assert.ThrowsAsync<SftpException>(async () =>
            await client.EnumerateAsync(missing, cancellation).ToListAsync(cancellation)
        );

        Assert.Equal(SftpError.NoSuchFile, refused.Reason);
        Assert.Equal(missing, refused.Path);
        Assert.Null(await client.TryGetAttributesAsync(missing, cancellationToken: cancellation));
        Assert.Null(await client.TryOpenFileAsync(missing, cancellationToken: cancellation));
        Assert.False(await client.DeleteFileAsync(missing, cancellation));
        Assert.False(await client.DeleteDirectoryAsync(missing, cancellation));
    }

    // SYMLINK has its two paths in OpenSSH's order, which is not that of the protocol, so the host says which way a link leads.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.AllIds), MemberType = typeof(AnnouncedServers))]
    public async Task Makes_links_and_reads_them(string server)
    {
        await using SftpClient client = await OpenAsync(server);
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        await AskHostAsync("printf hello > file; touch -d @1100000000 file");
        string link = RemotePath("link");
        string dangling = RemotePath("dangling");

        await client.CreateSymbolicLinkAsync(link, "file", cancellation);
        await client.CreateSymbolicLinkAsync(dangling, "nowhere", cancellation);
        await client.CreateHardLinkAsync(RemotePath("hard"), RemotePath("file"), cancellation);
        DateTimeOffset time = DateTimeOffset.FromUnixTimeSeconds(1_200_000_000);
        await client.SetTimesAsync(link, time, time, followLinks: false, cancellation);

        Assert.Equal("file nowhere", await AskHostAsync("echo $(readlink link) $(readlink dangling)"));
        Assert.Equal("2 1100000000 1200000000", await AskHostAsync("echo $(stat -c '%h %Y' file) $(stat -c %Y link)"));
        Assert.Equal("file", await client.ReadSymbolicLinkAsync(link, cancellation));
        Assert.Equal(SftpFileType.File, (await client.GetAttributesAsync(link, cancellationToken: cancellation)).Type);
        Assert.Equal(SftpFileType.SymbolicLink, (await client.GetAttributesAsync(link, followLinks: false, cancellation)).Type);
        Assert.Null(await client.TryGetAttributesAsync(dangling, cancellationToken: cancellation));

        // A link that leads nowhere is in the way as well.
        SftpException taken = await Assert.ThrowsAsync<SftpException>(() =>
            client.CreateSymbolicLinkAsync(dangling, "file", cancellation)
        );
        Assert.Equal(SftpError.FileAlreadyExists, taken.Reason);
        Assert.True(await client.DeleteFileAsync(link, cancellation));
        Assert.Equal("dangling file hard", await AskHostAsync("echo *"));
    }

    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.AllIds), MemberType = typeof(AnnouncedServers))]
    public async Task Renames_onto_another_file_only_when_told_to(string server)
    {
        await using SftpClient client = await OpenAsync(server);
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        await AskHostAsync("printf one > first; printf two > second; mkdir folder; touch folder/inner");
        string first = RemotePath("first");
        string second = RemotePath("second");

        SftpException refused = await Assert.ThrowsAsync<SftpException>(() =>
            client.RenameAsync(first, second, cancellationToken: cancellation)
        );

        Assert.Equal(SftpError.FileAlreadyExists, refused.Reason);
        Assert.Equal("one two", await AskHostAsync("echo $(cat first) $(cat second)"));

        await client.RenameAsync(first, second, overwrite: true, cancellation);
        await client.RenameAsync(RemotePath("folder"), RemotePath("moved"), cancellationToken: cancellation);

        Assert.Equal("one", await AskHostAsync("cat second"));
        Assert.Equal("moved moved/inner second", await AskHostAsync("echo $(find * | sort)"));
    }

    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.AllIds), MemberType = typeof(AnnouncedServers))]
    public async Task Sets_and_reads_attributes(string server)
    {
        await using SftpClient client = await OpenAsync(server);
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        await AskHostAsync("printf hello > file");
        string file = RemotePath("file");
        DateTimeOffset read = DateTimeOffset.FromUnixTimeSeconds(1_234_567_890);
        DateTimeOffset written = DateTimeOffset.FromUnixTimeSeconds(987_654_321);

        await client.SetPermissionsAsync(
            file,
            UnixFileMode.UserRead | UnixFileMode.OtherExecute,
            cancellationToken: cancellation
        );
        await client.SetTimesAsync(file, read, written, cancellationToken: cancellation);
        SftpAttributes attributes = await client.GetAttributesAsync(file, cancellationToken: cancellation);

        Assert.Equal("401 1234567890 987654321", await AskHostAsync("stat -c '%a %X %Y' file"));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.OtherExecute, attributes.Permissions);
        Assert.Equal(read, attributes.LastAccessTime);
        Assert.Equal(written, attributes.LastWriteTime);
        Assert.Equal(await AskHostAsync("stat -c '%u %g' file"), $"{attributes.UserId} {attributes.GroupId}");
    }

    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.AllIds), MemberType = typeof(AnnouncedServers))]
    public async Task Knows_owners_and_gives_no_file_away(string server)
    {
        await using SftpClient client = await OpenAsync(server);
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        await AskHostAsync("touch file");
        string file = RemotePath("file");
        SftpAttributes attributes = await client.GetAttributesAsync(file, cancellationToken: cancellation);
        uint user = Assert.NotNull(attributes.UserId);
        uint group = Assert.NotNull(attributes.GroupId);

        // Everybody may give a file the owner that it has, and only root another one.
        await client.SetOwnerAsync(file, user, group, cancellationToken: cancellation);
        SftpException refused = await Assert.ThrowsAsync<SftpException>(() =>
            client.SetOwnerAsync(file, 0, 0, cancellationToken: cancellation)
        );
        Assert.Equal(SftpError.PermissionDenied, refused.Reason);

        SftpOwnerNames? names = await client.TryGetOwnerNamesAsync([user, 4_000_000_000], [group], cancellation);
        if (client.Extensions.HasFlag(SftpExtensions.UsersGroupsById))
        {
            Assert.NotNull(names);
            Assert.Equal(KeyValuePair.Create(user, "darkraise"), Assert.Single(names.Users));
            Assert.Equal(KeyValuePair.Create(group, "darkraise"), Assert.Single(names.Groups));
        }
        else
        {
            Assert.Null(names);
        }
    }

    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.AllIds), MemberType = typeof(AnnouncedServers))]
    public async Task Measures_the_volume(string server)
    {
        await using SftpClient client = await OpenAsync(server);

        SftpVolume? volume = await client.TryGetVolumeAsync(RemoteFolder, TestContext.Current.CancellationToken);

        // The blocks, their size and the longest name.
        string[] numbers = (await AskHostAsync("stat -f -c '%b %S %l' .")).Split(' ');
        long[] expected = [.. numbers.Select(number => long.Parse(number, CultureInfo.InvariantCulture))];
        Assert.NotNull(volume);
        Assert.Equal(expected[0] * expected[1], volume.TotalBytes);
        Assert.Equal(expected[2], volume.MaxNameLength);
        Assert.InRange(volume.FreeBytes, volume.AvailableBytes, volume.TotalBytes);
        Assert.False(volume.IsReadOnly);
    }

    // The SFTP server that Dropbear runs has an extension for home directories that gives the caller's own, whoever is asked for.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.AllIds), MemberType = typeof(AnnouncedServers))]
    public async Task Finds_home_directories(string server)
    {
        await using SftpClient client = await OpenAsync(server);
        CancellationToken cancellation = TestContext.Current.CancellationToken;

        Assert.Equal("/home/darkraise", await client.TryGetHomeDirectoryAsync(cancellationToken: cancellation));
        Assert.Equal("/root", await client.TryGetHomeDirectoryAsync("root", cancellation));
        Assert.Null(await client.TryGetHomeDirectoryAsync("nobody-of-that-name", cancellation));
        Assert.Equal("/home/darkraise", await client.GetRealPathAsync(".", cancellation));
        Assert.Equal($"/home/darkraise/{RemoteFolder}", await client.GetRealPathAsync($"~/{RemoteFolder}", cancellation));
        Assert.Equal("/root", await client.GetRealPathAsync("~root", cancellation));
    }
}
