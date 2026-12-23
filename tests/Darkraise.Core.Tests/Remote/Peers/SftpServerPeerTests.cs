using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh;

namespace Darkraise.Tests.Remote.Peers;

// The scripted SFTP server against draft-ietf-secsh-filexfer-02 and what OpenSSH's sftp-server makes of each request. The
// client here speaks by hand, with the numbers of the draft written out, so that no mistake of the module cancels itself out.
public sealed class SftpServerPeerTests
{
    private const byte Init = 1;
    private const byte Version = 2;
    private const byte Open = 3;
    private const byte Close = 4;
    private const byte Read = 5;
    private const byte Write = 6;
    private const byte LStat = 7;
    private const byte FStat = 8;
    private const byte SetStat = 9;
    private const byte FSetStat = 10;
    private const byte OpenDir = 11;
    private const byte ReadDir = 12;
    private const byte Remove = 13;
    private const byte MkDir = 14;
    private const byte RmDir = 15;
    private const byte RealPath = 16;
    private const byte Stat = 17;
    private const byte Rename = 18;
    private const byte ReadLink = 19;
    private const byte SymLink = 20;
    private const byte Status = 101;
    private const byte Handle = 102;
    private const byte Data = 103;
    private const byte Names = 104;
    private const byte Attributes = 105;
    private const byte Extended = 200;
    private const byte ExtendedReply = 201;

    // The flags of an OPEN.
    private const uint ToRead = 1;
    private const uint ToWrite = 2;
    private const uint ToAppend = 4;
    private const uint Creating = 8;
    private const uint Truncating = 16;
    private const uint Exclusively = 32;

    // What a STATUS of OpenSSH says.
    private const string Ok = "0 Success";
    private const string AtEnd = "1 End of file";
    private const string NotThere = "2 No such file";
    private const string Denied = "3 Permission denied";
    private const string Failed = "4 Failure";
    private const string BadMessage = "5 Bad message";
    private const string Unsupported = "8 Operation unsupported";

    // Above what a file's offset can be.
    private const ulong TooFar = 0x8000_0000_0000_0000;

    // 2026-01-02 03:04:05 UTC, the time of what a test adds.
    private const uint Added = 1_767_323_045;

    private static readonly (SftpExtensions Extension, string Announced)[] Extensions =
    [
        (SftpExtensions.PosixRename, "posix-rename@openssh.com 1"),
        (SftpExtensions.StatVfs, "statvfs@openssh.com 2"),
        (SftpExtensions.FStatVfs, "fstatvfs@openssh.com 2"),
        (SftpExtensions.HardLink, "hardlink@openssh.com 1"),
        (SftpExtensions.FSync, "fsync@openssh.com 1"),
        (SftpExtensions.LSetStat, "lsetstat@openssh.com 1"),
        (SftpExtensions.Limits, "limits@openssh.com 1"),
        (SftpExtensions.ExpandPath, "expand-path@openssh.com 1"),
        (SftpExtensions.CopyData, "copy-data 1"),
        (SftpExtensions.HomeDirectory, "home-directory 1"),
        (SftpExtensions.UsersGroupsById, "users-groups-by-id@openssh.com 1"),
    ];

    // Whether this thread is inside a call to the server.
    [ThreadStatic]
    private static bool _isCalling;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = 30_000)]
    public async Task INIT_is_answered_with_version_3_and_the_extensions_of_OpenSSH()
    {
        await using RawClient client = await RawClient.ConnectAsync(new SftpPeerFiles());
        await client.SendAsync([0, 0, 0, 5, 1, 0, 0, 0, 3]);
        Message version = await client.NextAsync();
        Assert.Equal((Version, 3u), (version.Type, version.Id));
        Assert.Equal(Extensions.Select(static row => row.Announced), AnnouncedBy(version));

        // Another version, or the same once more, changes nothing.
        await client.SendAsync([0, 0, 0, 5, 1, 0, 0, 0, 6]);
        Message again = await client.NextAsync();
        Assert.Equal((Version, 3u), (again.Type, again.Id));
        Assert.Equal(version.Body, again.Body);
    }

    [Fact(Timeout = 30_000)]
    public async Task An_extension_that_is_not_announced_is_not_there()
    {
        SftpExtensions all = new SftpServerPeerOptions().Extensions;
        List<string> wrong = [];
        foreach ((SftpExtensions extension, string row) in Extensions)
        {
            var options = new SftpServerPeerOptions { Extensions = all & ~extension };
            await using RawClient client = await RawClient.ConnectAsync(new SftpPeerFiles(), options);
            await client.SendAsync(Request(Init, 3));
            string[] announced = AnnouncedBy(await client.NextAsync());
            string answer = await client.TellAsync(Extended, row.Split(' ')[0], "", "", 0ul);
            if (
                answer != Unsupported
                || !announced.SequenceEqual(Extensions.Select(static x => x.Announced).Where(x => x != row))
            )
            {
                wrong.Add($"without {row}: {answer}, and announced are {string.Join(", ", announced)}");
            }
        }

        Assert.Empty(wrong);
        await using RawClient bare = await RawClient.ConnectAsync(
            new SftpPeerFiles(),
            new SftpServerPeerOptions { Extensions = SftpExtensions.None }
        );
        await bare.SendAsync(Request(Init, 3));
        Assert.Empty((await bare.NextAsync()).Body);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_file_is_made_written_read_and_closed()
    {
        var files = new SftpPeerFiles();
        await using RawClient client = await RawClient.OpenAsync(files);
        byte[] handle = StringOf(
            Handle,
            await client.AskAsync(Open, "notes", ToRead | ToWrite | Creating | Truncating, 4u, 0x81A0u)
        );
        Assert.Equal(1, client.Peer.OpenHandles);
        Assert.Equal(Ok, await client.TellAsync(Write, handle, 0ul, "hello"));
        Assert.Equal(Ok, await client.TellAsync(Write, handle, 7ul, "you"));
        Assert.Equal(Ok, await client.TellAsync(Write, handle, 90ul, ""));
        Assert.Equal(Ok, await client.TellAsync(Extended, "fsync@openssh.com", handle));

        // The hole is of zeros, and a READ that reaches behind the end brings what there is.
        Assert.Equal("ello\0\0you"u8.ToArray(), StringOf(Data, await client.AskAsync(Read, handle, 1ul, 100u)));
        Assert.Equal("ll"u8.ToArray(), StringOf(Data, await client.AskAsync(Read, handle, 2ul, 2u)));
        Assert.Empty(StringOf(Data, await client.AskAsync(Read, handle, 2ul, 0u)));
        Assert.Equal(AtEnd, await client.TellAsync(Read, handle, 10ul, 1u));
        Assert.Equal(Ok, await client.TellAsync(Close, handle));
        Assert.Equal(0, client.Peer.OpenHandles);
        Assert.Equal("hello\0\0you"u8, files.Read("/home/user/notes"));
        Assert.Equal(Mode("0640"), files.Find("/home/user/notes")?.Permissions);

        // To open it again leaves it as it is, unless it is to be truncated.
        Assert.Equal(Ok, await client.TellAsync(Close, await client.HandleAsync("notes", ToWrite | Creating)));
        Assert.Equal(10L, files.Find("notes")?.Length);
        Assert.Equal(Ok, await client.TellAsync(Close, await client.HandleAsync("notes", ToWrite | Creating | Truncating)));
        Assert.Empty(files.Read("notes"));
        Assert.Equal(Mode("0640"), files.Find("notes")?.Permissions);
    }

    [Fact(Timeout = 30_000)]
    public async Task What_is_written_to_a_file_opened_to_append_goes_behind_its_end()
    {
        var files = new SftpPeerFiles();
        files.AddFile("log", "one"u8);
        await using RawClient client = await RawClient.OpenAsync(files);
        byte[] log = await client.HandleAsync("log", ToWrite | ToAppend);
        Assert.Equal(Ok, await client.TellAsync(Write, log, 0ul, " two"));
        Assert.Equal(Ok, await client.TellAsync(Write, log, TooFar, " three"));
        Assert.Equal("one two three"u8, files.Read("log"));

        // For a copy as well.
        files.AddFile("more", " four"u8);
        byte[] more = await client.HandleAsync("more");
        Assert.Equal(Ok, await client.TellAsync(Extended, "copy-data", more, 0ul, 0ul, log, 0ul));
        Assert.Equal("one two three four"u8, files.Read("log"));
    }

    // The flags, the size, the user and the group, the type with the permissions, the last access and the last write.
    [Fact(Timeout = 30_000)]
    public async Task Attributes_are_sent_as_the_draft_has_them()
    {
        var files = new SftpPeerFiles();
        files.AddFile("file", "hello"u8, Mode("4640"), DateTimeOffset.FromUnixTimeSeconds(1_792_067_696));
        files.AddDirectory("folder");
        files.AddLink("link", "file");
        await using RawClient client = await RawClient.OpenAsync(files);
        byte[] file = BodyOf(Attributes, await client.AskAsync(Stat, "/home/user/file"));
        Assert.Equal(
            "0000000F" + "0000000000000005" + "000003E8000003E8" + "000089A0" + "6AD0C8706AD0C870",
            Convert.ToHexString(file)
        );
        Assert.Equal(file, BodyOf(Attributes, await client.AskAsync(LStat, "file")));
        Assert.Equal(file, BodyOf(Attributes, await client.AskAsync(Stat, "link")));
        Assert.Equal(file, BodyOf(Attributes, await client.AskAsync(FStat, await client.HandleAsync("file"))));
        Assert.Equal(
            Pack(0xFu, 4ul, 1000u, 1000u, 0xA1FFu, Added, Added),
            BodyOf(Attributes, await client.AskAsync(LStat, "link"))
        );
        Assert.Equal(
            Pack(0xFu, 4096ul, 1000u, 1000u, 0x41EDu, Added, Added),
            BodyOf(Attributes, await client.AskAsync(Stat, "folder"))
        );
        Assert.Equal(Pack(0xFu, 4096ul, 0u, 0u, 0x41EDu, Added, Added), BodyOf(Attributes, await client.AskAsync(Stat, "/")));
    }

    [Fact(Timeout = 30_000)]
    public async Task What_a_client_sets_is_set_and_nothing_else()
    {
        var files = new SftpPeerFiles();
        files.AddFile("file", "hello"u8);
        files.AddLink("link", "file");
        await using RawClient client = await RawClient.OpenAsync(files);
        byte[] handle = await client.HandleAsync("file", ToWrite);
        SftpAttributes before = files.Find("file")!;

        // By path, through a link and by handle. The type among the permissions is passed over, as are pairs that nobody knows.
        Assert.Equal(Ok, await client.TellAsync(SetStat, "file", 4u, 0x89E8u));
        Assert.Equal(before with { Permissions = Mode("4750") }, files.Find("file"));
        Assert.Equal(Ok, await client.TellAsync(SetStat, "link", 8u, 100u, 200u));
        SftpAttributes timed = before with
        {
            Permissions = Mode("4750"),
            LastAccessTime = DateTimeOffset.FromUnixTimeSeconds(100),
            LastWriteTime = DateTimeOffset.FromUnixTimeSeconds(200),
        };
        Assert.Equal(timed, files.Find("file"));
        Assert.Equal(Ok, await client.TellAsync(FSetStat, handle, 0x8000_0004u, 0x180u, 1u, "key", "value"));
        Assert.Equal(timed with { Permissions = Mode("0600") }, files.Find("file"));
        Assert.Equal(Ok, await client.TellAsync(FSetStat, handle, 0u));
        Assert.Equal(timed with { Permissions = Mode("0600") }, files.Find("file"));

        // Cut and grown, and all of it at once. Whoever gives a file away has no say in it any more.
        Assert.Equal(Ok, await client.TellAsync(FSetStat, handle, 1u, 2ul));
        Assert.Equal("he"u8, files.Read("file"));
        Assert.Equal(Ok, await client.TellAsync(SetStat, "file", 0xFu, 4ul, 7u, 8u, 0x1A4u, 300u, 400u));
        Assert.Equal("he\0\0"u8, files.Read("file"));
        Assert.Equal(
            new SftpAttributes
            {
                Type = SftpFileType.File,
                Length = 4,
                UserId = 7,
                GroupId = 8,
                Permissions = Mode("0644"),
                LastAccessTime = DateTimeOffset.FromUnixTimeSeconds(300),
                LastWriteTime = DateTimeOffset.FromUnixTimeSeconds(400),
            },
            files.Find("file")
        );
        Assert.Equal(Denied, await client.TellAsync(SetStat, "file", 4u, 0x1FFu));

        // lsetstat means the link itself.
        Assert.Equal(Ok, await client.TellAsync(Extended, "lsetstat@openssh.com", "link", 8u, 500u, 600u));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(600), files.Find("link")?.LastWriteTime);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(400), files.Find("file")?.LastWriteTime);
    }

    // The last failure is the answer, and what can be done is done all the same.
    [Fact(Timeout = 30_000)]
    public async Task A_change_that_fails_does_not_stop_the_ones_behind_it()
    {
        var files = new SftpPeerFiles();
        files.AddDirectory("folder");
        await using RawClient client = await RawClient.OpenAsync(files);
        Assert.Equal(Failed, await client.TellAsync(SetStat, "folder", 0x5u, 9ul, 0x1C0u));
        Assert.Equal(Mode("0700"), files.Find("folder")?.Permissions);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_listing_has_each_name_once_and_at_most_a_hundred_an_answer()
    {
        var files = new SftpPeerFiles();
        string[] expected = [.. Enumerable.Range(0, 250).Select(static i => i.ToString("D3", CultureInfo.InvariantCulture))];
        foreach (string name in expected)
        {
            files.AddFile($"many/{name}", []);
        }

        await using RawClient client = await RawClient.OpenAsync(files);
        byte[] handle = await client.ListAsync("many");
        List<string> names = [];
        foreach (int count in new[] { 100, 100, 52 })
        {
            List<ListedName> listed = NamesIn(await client.AskAsync(ReadDir, handle));
            Assert.Equal(count, listed.Count);
            names.AddRange(listed.Select(static name => name.Name));
        }

        Assert.Equal(AtEnd, await client.TellAsync(ReadDir, handle));
        Assert.Equal(AtEnd, await client.TellAsync(ReadDir, handle));
        Assert.Equal(Ok, await client.TellAsync(Close, handle));
        Assert.Equal([".", ".."], names.Take(2));
        Assert.Equal(expected, names.Skip(2).Order(StringComparer.Ordinal));
    }

    // The long name is that of `ls -l`, with the hour for what is younger than half a year.
    [Fact(Timeout = 30_000)]
    public async Task A_listing_says_what_each_name_is()
    {
        var clock = new ManualClock();
        var files = new SftpPeerFiles();
        files.AddFile("box/file", "hello"u8);
        files.AddFile("box/late", "hello"u8, Mode("7751"), new DateTimeOffset(2026, 10, 15, 12, 34, 56, TimeSpan.Zero));
        files.AddFile("box/later", "hello"u8, Mode("7000"), clock.GetUtcNow() + TimeSpan.FromDays(1));
        files.AddDirectory("box/folder/inner");
        files.AddLink("box/link", "file");
        await using RawClient client = await RawClient.OpenAsync(files, new SftpServerPeerOptions { Time = clock });
        Assert.Equal(Ok, await client.TellAsync(SetStat, "box/file", 0xAu, 42u, 0u, Added, Added));
        List<ListedName> listed = NamesIn(await client.AskAsync(ReadDir, await client.ListAsync("box")));
        Assert.Equal(
            [
                "-rw-r--r--    1 42       root            5 Jan  2  2026 file",
                "-rwsr-s--t    1 user     user            5 Oct 15 12:34 late",
                "---S--S--T    1 user     user            5 Oct 17  2026 later",
                "drwxr-xr-x    3 user     user         4096 Jan  2  2026 folder",
                "lrwxrwxrwx    1 user     user            4 Jan  2  2026 link",
            ],
            listed.Skip(2).Select(static name => name.LongName)
        );
        foreach (ListedName name in listed)
        {
            Assert.Equal(BodyOf(Attributes, await client.AskAsync(LStat, $"box/{name.Name}")), name.Attributes);
        }

        List<ListedName> homes = NamesIn(await client.AskAsync(ReadDir, await client.ListAsync("/")));
        Assert.Equal(
            "drwxr-xr-x    3 root     root         4096 Jan  2  2026 home",
            homes.Single(x => x.Name == "home").LongName
        );
    }

    [Fact(Timeout = 30_000)]
    public async Task Names_are_made_moved_and_taken_away()
    {
        var files = new SftpPeerFiles();
        files.AddFile("file", "hello"u8);
        files.AddFile("other", "other"u8);
        await using RawClient client = await RawClient.OpenAsync(files);
        Assert.Equal(Ok, await client.TellAsync(MkDir, "folder", 0u));
        Assert.Equal(Ok, await client.TellAsync(MkDir, "folder/deep/", 4u, 0x43E8u));
        Assert.Equal(Mode("1750"), files.Find("folder/deep")?.Permissions);
        Assert.Equal(Ok, await client.TellAsync(Rename, "file", "folder/file"));
        Assert.Equal(Ok, await client.TellAsync(Rename, "folder/deep", "deep"));
        Assert.Equal(["/home/user/deep", "/home/user/folder", "/home/user/folder/file", "/home/user/other"], files.Paths);

        // posix-rename replaces, a directory too when it is empty.
        Assert.Equal(Ok, await client.TellAsync(Extended, "posix-rename@openssh.com", "folder/file", "other"));
        Assert.Equal("hello"u8, files.Read("other"));
        Assert.Equal(Ok, await client.TellAsync(Extended, "posix-rename@openssh.com", "deep", "folder"));
        Assert.Equal(["/home/user/folder", "/home/user/other"], files.Paths);
        Assert.Equal(Mode("1750"), files.Find("folder")?.Permissions);

        // Two names of one file.
        Assert.Equal(Ok, await client.TellAsync(Extended, "hardlink@openssh.com", "other", "twin"));
        Assert.Equal(Ok, await client.TellAsync(Write, await client.HandleAsync("twin", ToWrite), 0ul, "J"));
        Assert.Equal("Jello"u8, files.Read("other"));
        Assert.Equal(Ok, await client.TellAsync(Extended, "posix-rename@openssh.com", "twin", "other"));
        Assert.Equal(["/home/user/folder", "/home/user/other", "/home/user/twin"], files.Paths);

        Assert.Equal(Ok, await client.TellAsync(Remove, "other"));
        Assert.Equal(Ok, await client.TellAsync(Remove, "twin"));
        Assert.Equal(Ok, await client.TellAsync(RmDir, "folder"));
        Assert.Empty(files.Paths);
    }

    // OpenSSH's order is target, link.
    [Fact(Timeout = 30_000)]
    public async Task Links_are_made_read_and_followed()
    {
        var files = new SftpPeerFiles();
        files.AddFile("folder/file", "hello"u8);
        await using RawClient client = await RawClient.OpenAsync(files);
        Assert.Equal(Ok, await client.TellAsync(SymLink, "folder", "link"));
        Assert.Equal(SftpFileType.SymbolicLink, files.Find("link")?.Type);
        Assert.Equal(Pack(1u, "folder", "folder", 0u), BodyOf(Names, await client.AskAsync(ReadLink, "link")));
        Assert.Equal("hello"u8, files.Read("link/file"));
        Assert.Equal(
            "hello"u8.ToArray(),
            StringOf(Data, await client.AskAsync(Read, await client.HandleAsync("link/file"), 0ul, 9u))
        );

        // To rename a link or to remove it means the link, and to write through one that leads nowhere makes a file there.
        Assert.Equal(Ok, await client.TellAsync(Rename, "link", "moved"));
        Assert.Equal(Ok, await client.TellAsync(Remove, "moved"));
        Assert.Equal(["/home/user/folder", "/home/user/folder/file"], files.Paths);
        Assert.Equal(Ok, await client.TellAsync(SymLink, "/home/user/made", "lost"));
        Assert.Equal(Ok, await client.TellAsync(Close, await client.HandleAsync("lost", ToWrite | Creating)));
        Assert.Equal(SftpFileType.File, files.Find("made")?.Type);
    }

    [Theory(Timeout = 30_000)]
    [InlineData(".", "/home/user")]
    [InlineData("", "/home/user")]
    [InlineData("..", "/home")]
    [InlineData("/", "/")]
    [InlineData("/../..", "/")]
    [InlineData("//home///user/", "/home/user")]
    [InlineData("missing", "/home/user/missing")]
    [InlineData("folder/./deep/../file", "/home/user/folder/file")]
    [InlineData("link", "/home/user/folder/file")]
    [InlineData("folder/up/link", "/home/user/folder/file")]
    [InlineData("lost", "/nowhere")]
    [InlineData("lost/..", null)]
    [InlineData("missing/x", null)]
    [InlineData("link/x", null)]
    [InlineData("loop", null)]
    public async Task A_path_becomes_a_real_one(string path, string? expected)
    {
        var files = new SftpPeerFiles();
        files.AddDirectory("folder/deep");
        files.AddFile("folder/file", []);
        files.AddLink("folder/up", "..");
        files.AddLink("link", "folder/file");
        files.AddLink("lost", "/nowhere");
        files.AddLink("loop", "loop");
        await using RawClient client = await RawClient.OpenAsync(files);
        Message[] answers =
        [
            await client.AskAsync(RealPath, path),
            await client.AskAsync(Extended, "expand-path@openssh.com", path),
        ];
        foreach (Message answer in answers)
        {
            if (expected is null)
            {
                Assert.Equal(NotThere, StatusOf(answer));
            }
            else
            {
                Assert.Equal(Pack(1u, expected, expected, 0u), BodyOf(Names, answer));
            }
        }
    }

    [Theory(Timeout = 30_000)]
    [InlineData("~", "/home/user")]
    [InlineData("~/", "/home/user")]
    [InlineData("~/a/../b", null)]
    [InlineData("~/b", "/home/user/b")]
    [InlineData("~user/b", "/home/user/b")]
    [InlineData("~root", "/root")]
    public async Task A_tilde_becomes_a_home_directory(string path, string? expected)
    {
        await using RawClient client = await RawClient.OpenAsync(new SftpPeerFiles());
        Message answer = await client.AskAsync(Extended, "expand-path@openssh.com", path);
        if (expected is null)
        {
            Assert.Equal(NotThere, StatusOf(answer));
        }
        else
        {
            Assert.Equal(Pack(1u, expected, expected, 0u), BodyOf(Names, answer));
        }

        // REALPATH knows no tilde.
        Assert.Equal(Pack(1u, "/home/user/~", "/home/user/~", 0u), BodyOf(Names, await client.AskAsync(RealPath, "~")));
    }

    [Fact(Timeout = 30_000)]
    public async Task The_extensions_tell_of_the_server_and_its_users()
    {
        await using RawClient client = await RawClient.OpenAsync(new SftpPeerFiles());
        Assert.Equal(
            Pack(262_144ul, 261_120ul, 261_120ul, 1_019ul),
            BodyOf(ExtendedReply, await client.AskAsync(Extended, "limits@openssh.com"))
        );
        foreach ((string user, string home) in new[] { ("", "/home/user"), ("user", "/home/user"), ("root", "/root") })
        {
            Message answer = await client.AskAsync(Extended, "home-directory", user);
            Assert.Equal(Pack(1u, home, home, 0u), BodyOf(Names, answer));
        }

        // An id that nobody has gets an empty name.
        Message owners = await client.AskAsync(
            Extended,
            "users-groups-by-id@openssh.com",
            Pack(0u, 42u, 1000u),
            Pack(1000u, 7u, 0u, 0u)
        );
        Assert.Equal(Pack(Pack("root", "", "user"), Pack("user", "", "root", "root")), BodyOf(ExtendedReply, owners));

        // bsize, frsize, blocks, bfree, bavail, files, ffree, favail, fsid, flag, namemax.
        byte[] volume = BodyOf(ExtendedReply, await client.AskAsync(Extended, "statvfs@openssh.com", "/home/user"));
        ulong[] numbers = [.. volume.Chunk(sizeof(ulong)).Select(static part => BinaryPrimitives.ReadUInt64BigEndian(part))];
        Assert.Equal(11, numbers.Length);
        Assert.True(numbers[0] > 0 && numbers[1] > 0);
        Assert.True(numbers[2] > numbers[3] && numbers[3] >= numbers[4] && numbers[4] > 0);
        Assert.True(numbers[5] > numbers[6] && numbers[6] >= numbers[7] && numbers[7] > 0);
        Assert.Equal((0ul, 255ul), (numbers[9], numbers[10]));
        byte[] handle = await client.HandleAsync("new", ToWrite | Creating);
        Assert.Equal(volume, BodyOf(ExtendedReply, await client.AskAsync(Extended, "fstatvfs@openssh.com", handle)));
    }

    // It goes in steps of 64 KiB, and one that finds nothing where bytes were asked for is the end.
    [Theory(Timeout = 30_000)]
    [InlineData(0, 0, 0, Ok, 100_000)]
    [InlineData(100, 0, 7, Ok, 99_900)]
    [InlineData(1_000, 70_000, 50, Ok, 70_000)]
    [InlineData(0, 100_000, 0, Ok, 100_000)]
    [InlineData(0, 131_072, 0, Ok, 100_000)]
    [InlineData(0, 131_073, 0, AtEnd, 100_000)]
    [InlineData(100_000, 0, 0, Ok, 0)]
    [InlineData(100_000, 1, 0, AtEnd, 0)]
    [InlineData(100_001, 1, 0, AtEnd, 0)]
    public async Task Bytes_are_copied_from_one_file_to_another(long from, long length, long to, string expected, int copied)
    {
        var files = new SftpPeerFiles();
        files.AddPattern("source", 100_000);
        await using RawClient client = await RawClient.OpenAsync(files);
        byte[] source = await client.HandleAsync("source");
        byte[] target = await client.HandleAsync("target", ToWrite | Creating);
        Assert.Equal(
            expected,
            await client.TellAsync(Extended, "copy-data", source, (ulong)from, (ulong)length, target, (ulong)to)
        );
        byte[] result = files.Read("target");
        Assert.Equal(copied == 0 ? 0 : to + copied, result.Length);
        Assert.True(copied == 0 || SftpPeerFiles.IsPattern(from, result.AsSpan((int)to)));
    }

    // Each row has files and a session of its own.
    [Fact(Timeout = 30_000)]
    public async Task It_refuses_with_the_codes_of_OpenSSH()
    {
        const string CopyData = "copy-data";
        const string FSync = "fsync@openssh.com";
        const string HardLink = "hardlink@openssh.com";
        const string LSetStat = "lsetstat@openssh.com";
        const string PosixRename = "posix-rename@openssh.com";
        string name255 = new('n', 255);
        string path4095 = string.Concat(Enumerable.Repeat("./", 2_044)) + "newdir/";
        (string Expected, string What, Func<RawClient, Task<string>> Ask)[] rows =
        [
            (AtEnd, "READ at the end", async c => await c.TellAsync(Read, await c.HandleAsync("file"), 5ul, 10u)),
            (AtEnd, "READ behind the end", async c => await c.TellAsync(Read, await c.HandleAsync("file"), 500ul, 10u)),
            (AtEnd, "READ of an empty file", async c => await c.TellAsync(Read, await c.HandleAsync("none"), 0ul, 10u)),
            (NotThere, "STAT of nothing", c => c.TellAsync(Stat, "missing")),
            (NotThere, "STAT of an empty path", c => c.TellAsync(Stat, "")),
            (NotThere, "STAT of a link that leads nowhere", c => c.TellAsync(Stat, "lost")),
            (NotThere, "STAT through a file", c => c.TellAsync(Stat, "file/x")),
            (NotThere, "STAT of a file as a directory", c => c.TellAsync(Stat, "file/")),
            (NotThere, "STAT of a link that leads to itself", c => c.TellAsync(Stat, "loop")),
            (NotThere, "LSTAT of nothing", c => c.TellAsync(LStat, "missing")),
            (NotThere, "SETSTAT of nothing", c => c.TellAsync(SetStat, "missing", 4u, 0x180u)),
            (NotThere, "lsetstat of nothing", c => c.TellAsync(Extended, LSetStat, "missing", 8u, 1u, 1u)),
            (NotThere, "OPEN of nothing to read", c => c.TellAsync(Open, "missing", ToRead, 0u)),
            (NotThere, "OPEN of nothing to write", c => c.TellAsync(Open, "missing", ToWrite | Truncating, 0u)),
            (NotThere, "OPEN of a new file where no directory is", c => c.TellAsync(Open, "missing/x", ToWrite | Creating, 0u)),
            (NotThere, "OPEN of a new file in a file", c => c.TellAsync(Open, "file/x", ToWrite | Creating, 0u)),
            (NotThere, "OPENDIR of nothing", c => c.TellAsync(OpenDir, "missing")),
            (NotThere, "OPENDIR of a file", c => c.TellAsync(OpenDir, "file")),
            (NotThere, "REMOVE of nothing", c => c.TellAsync(Remove, "missing")),
            (NotThere, "RMDIR of nothing", c => c.TellAsync(RmDir, "missing")),
            (NotThere, "RMDIR of a file", c => c.TellAsync(RmDir, "file")),
            (NotThere, "RMDIR of a link to a directory", c => c.TellAsync(RmDir, "way")),
            (NotThere, "MKDIR where no directory is", c => c.TellAsync(MkDir, "missing/x", 0u)),
            (NotThere, "READLINK of nothing", c => c.TellAsync(ReadLink, "missing")),
            (NotThere, "SYMLINK without a target", c => c.TellAsync(SymLink, "", "new")),
            (NotThere, "SYMLINK where no directory is", c => c.TellAsync(SymLink, "file", "missing/x")),
            (NotThere, "RENAME of nothing", c => c.TellAsync(Rename, "missing", "new")),
            (NotThere, "RENAME to where no directory is", c => c.TellAsync(Rename, "file", "missing/x")),
            (NotThere, "posix-rename of nothing", c => c.TellAsync(Extended, PosixRename, "missing", "file")),
            (NotThere, "posix-rename of a directory over a file", c => c.TellAsync(Extended, PosixRename, "empty", "file")),
            (NotThere, "hardlink to nothing", c => c.TellAsync(Extended, HardLink, "missing", "new")),
            (NotThere, "statvfs of nothing", c => c.TellAsync(Extended, "statvfs@openssh.com", "missing")),
            ("2 no such user", "expand-path of nobody's", c => c.TellAsync(Extended, "expand-path@openssh.com", "~nobody/x")),
            (NotThere, "READ of what is open to write", async c => await c.TellAsync(Read, await c.ToWriteAsync(), 0ul, 1u)),
            (
                NotThere,
                "WRITE to what is open to read",
                async c => await c.TellAsync(Write, await c.HandleAsync("file"), 0ul, "x")
            ),
            (
                NotThere,
                "copy-data out of what is open to write",
                async c => await c.TellAsync(Extended, CopyData, await c.ToWriteAsync(), 0ul, 0ul, await c.NewAsync(), 0ul)
            ),
            (
                NotThere,
                "copy-data into what is open to read",
                async c =>
                    await c.TellAsync(Extended, CopyData, await c.HandleAsync("file"), 0ul, 0ul, await c.HandleAsync("none"), 0ul)
            ),
            (NotThere, "CLOSE of a closed handle", async c => await c.TellAsync(Close, await c.ClosedAsync())),
            (NotThere, "CLOSE of what is no handle", c => c.TellAsync(Close, "12345")),
            (NotThere, "fsync on a closed handle", async c => await c.TellAsync(Extended, FSync, await c.ClosedAsync())),
            (
                NotThere,
                "copy-data from a closed handle",
                async c => await c.TellAsync(Extended, CopyData, new byte[] { 0, 0, 0, 9 }, 0ul, 0ul, await c.NewAsync(), 0ul)
            ),
            (
                NotThere,
                "copy-data to a closed handle",
                async c =>
                    await c.TellAsync(Extended, CopyData, await c.HandleAsync("file"), 0ul, 0ul, new byte[] { 0, 0, 0, 9 }, 0ul)
            ),
            (Denied, "OPEN to read without the right", c => c.TellAsync(Open, "private", ToRead, 0u)),
            (Denied, "OPEN to write without the right", c => c.TellAsync(Open, "private", ToWrite, 0u)),
            (Denied, "a size without the right to write", c => c.TellAsync(SetStat, "private", 1u, 0ul)),
            (Denied, "STAT in a directory that lets nobody through", c => c.TellAsync(Stat, "closed/inner")),
            (Denied, "OPENDIR without the right", c => c.TellAsync(OpenDir, "closed")),
            (Denied, "OPEN of a new file in a fixed directory", c => c.TellAsync(Open, "fixed/x", ToWrite | Creating, 0u)),
            (Denied, "MKDIR in a fixed directory", c => c.TellAsync(MkDir, "fixed/x", 0u)),
            (Denied, "MKDIR in root's", c => c.TellAsync(MkDir, "/x", 0u)),
            (Denied, "SYMLINK in a fixed directory", c => c.TellAsync(SymLink, "file", "fixed/x")),
            (Denied, "REMOVE in a fixed directory", c => c.TellAsync(Remove, "fixed/inner")),
            (Denied, "RENAME out of a fixed directory", c => c.TellAsync(Rename, "fixed/inner", "new")),
            (Denied, "posix-rename into a fixed directory", c => c.TellAsync(Extended, PosixRename, "file", "fixed/x")),
            (Denied, "the permissions of root's directory", c => c.TellAsync(SetStat, "/home", 4u, 0x1FFu)),
            (Denied, "the times of root's directory", c => c.TellAsync(SetStat, "/home", 8u, 1u, 1u)),
            (Denied, "hardlink to a directory", c => c.TellAsync(Extended, HardLink, "folder", "new")),
            (Failed, "MKDIR of what is there", c => c.TellAsync(MkDir, "folder", 0u)),
            (Failed, "MKDIR where a file is", c => c.TellAsync(MkDir, "file", 0u)),
            (Failed, "MKDIR where a link leads nowhere", c => c.TellAsync(MkDir, "lost", 0u)),
            (Failed, "OPEN of a file that has to be new", c => c.TellAsync(Open, "file", ToWrite | Creating | Exclusively, 0u)),
            (Failed, "OPEN where a link leads nowhere", c => c.TellAsync(Open, "lost", ToWrite | Creating | Exclusively, 0u)),
            (Failed, "OPEN of a directory to write", c => c.TellAsync(Open, "folder", ToWrite, 0u)),
            (Failed, "SYMLINK where a file is", c => c.TellAsync(SymLink, "none", "file")),
            (Failed, "RENAME over a file", c => c.TellAsync(Rename, "file", "none")),
            (Failed, "RENAME of a file to itself", c => c.TellAsync(Rename, "file", "file")),
            (Failed, "RENAME of a directory over an empty one", c => c.TellAsync(Rename, "folder", "empty")),
            (Failed, "RENAME of a link over a file", c => c.TellAsync(Rename, "link", "none")),
            (Failed, "posix-rename over a directory with names", c => c.TellAsync(Extended, PosixRename, "empty", "folder")),
            (Failed, "posix-rename of a file over a directory", c => c.TellAsync(Extended, PosixRename, "file", "empty")),
            (Failed, "hardlink where a file is", c => c.TellAsync(Extended, HardLink, "file", "none")),
            (Failed, "RMDIR of a directory with names", c => c.TellAsync(RmDir, "folder")),
            (Failed, "REMOVE of a directory", c => c.TellAsync(Remove, "empty")),
            (Failed, "the size of a directory", c => c.TellAsync(SetStat, "folder", 1u, 0ul)),
            (Failed, "the permissions of a link", c => c.TellAsync(Extended, LSetStat, "link", 4u, 0x180u)),
            (Failed, "home-directory of nobody", c => c.TellAsync(Extended, "home-directory", "nobody")),
            (Failed, "READ on a closed handle", async c => await c.TellAsync(Read, await c.ClosedAsync(), 0ul, 1u)),
            (Failed, "WRITE on a closed handle", async c => await c.TellAsync(Write, await c.ClosedAsync(), 0ul, "x")),
            (Failed, "FSTAT on a closed handle", async c => await c.TellAsync(FStat, await c.ClosedAsync())),
            (Failed, "FSETSTAT on a closed handle", async c => await c.TellAsync(FSetStat, await c.ClosedAsync(), 0u)),
            (Failed, "READDIR on a closed handle", async c => await c.TellAsync(ReadDir, await c.ClosedAsync())),
            (
                Failed,
                "fstatvfs on a closed handle",
                async c => await c.TellAsync(Extended, "fstatvfs@openssh.com", await c.ClosedAsync())
            ),
            (Failed, "READ on a listing", async c => await c.TellAsync(Read, await c.ListAsync("folder"), 0ul, 1u)),
            (Failed, "FSTAT on a listing", async c => await c.TellAsync(FStat, await c.ListAsync("folder"))),
            (Failed, "READDIR on a file", async c => await c.TellAsync(ReadDir, await c.HandleAsync("file"))),
            (Failed, "READ of a directory", async c => await c.TellAsync(Read, await c.HandleAsync("folder"), 0ul, 1u)),
            (
                Failed,
                "copy-data within a file",
                async c =>
                {
                    byte[] file = await c.HandleAsync("file", ToRead | ToWrite);
                    return await c.TellAsync(Extended, CopyData, file, 0ul, 1ul, file, 9ul);
                }
            ),
            (
                Failed,
                "copy-data between two names of a file",
                async c =>
                {
                    Assert.Equal(Ok, await c.TellAsync(Extended, HardLink, "file", "twin"));
                    byte[] file = await c.HandleAsync("file");
                    return await c.TellAsync(Extended, CopyData, file, 0ul, 1ul, await c.HandleAsync("twin", ToWrite), 9ul);
                }
            ),
            (BadMessage, "READLINK of a file", c => c.TellAsync(ReadLink, "file")),
            (BadMessage, "READLINK of a directory", c => c.TellAsync(ReadLink, "folder")),
            (Ok, "a name of 255 bytes", c => c.TellAsync(MkDir, name255, 0u)),
            (BadMessage, "a name of 256 bytes", c => c.TellAsync(MkDir, name255 + "n", 0u)),
            (BadMessage, "a name of 256 bytes in 128 characters", c => c.TellAsync(Stat, new string('\u00E4', 128))),
            (Ok, "a path of 4,095 bytes", c => c.TellAsync(MkDir, path4095, 0u)),
            (BadMessage, "a path of 4,096 bytes", c => c.TellAsync(MkDir, path4095 + "/", 0u)),
            (BadMessage, "READ from 2^63", async c => await c.TellAsync(Read, await c.HandleAsync("file"), TooFar, 1u)),
            (BadMessage, "WRITE to 2^63", async c => await c.TellAsync(Write, await c.ToWriteAsync(), TooFar, "x")),
            (
                BadMessage,
                "copy-data from 2^63",
                async c =>
                    await c.TellAsync(Extended, CopyData, await c.HandleAsync("file"), TooFar, 0ul, await c.NewAsync(), 0ul)
            ),
            (
                BadMessage,
                "copy-data to 2^63",
                async c =>
                    await c.TellAsync(Extended, CopyData, await c.HandleAsync("file"), 0ul, 0ul, await c.NewAsync(), TooFar)
            ),
            (BadMessage, "a size of 2^63", c => c.TellAsync(SetStat, "file", 1u, TooFar)),
            (
                BadMessage,
                "a size for what is open to read",
                async c => await c.TellAsync(FSetStat, await c.HandleAsync("file"), 1u, 0ul)
            ),
            (BadMessage, "the size of a link", c => c.TellAsync(Extended, LSetStat, "link", 1u, 0ul)),
            (BadMessage, "RENAME of a directory into itself", c => c.TellAsync(Rename, "folder", "folder/x")),
            (
                BadMessage,
                "posix-rename of a directory into itself",
                c => c.TellAsync(Extended, PosixRename, "folder", "folder/x")
            ),
            (Unsupported, "an extension that nobody knows", c => c.TellAsync(Extended, "x@example.com", 1u)),
            (Unsupported, "a message that nobody knows", c => c.TellAsync(99, "x")),
            // What one might take for a refusal.
            (Ok, "SETSTAT of nothing with nothing", c => c.TellAsync(SetStat, "missing", 0u)),
            (Ok, "posix-rename of a file to itself", c => c.TellAsync(Extended, PosixRename, "file", "file")),
            (Ok, "a path that ends with a NUL", c => c.TellAsync(Remove, "file\0")),
            (Ok, "RMDIR of an empty directory", c => c.TellAsync(RmDir, "empty/")),
        ];
        List<string> wrong = [];
        foreach ((string expected, string what, Func<RawClient, Task<string>> ask) in rows)
        {
            await using RawClient client = await RawClient.OpenAsync(SomeFiles());
            string answer = await ask(client);
            if (answer != expected)
            {
                wrong.Add($"{what}: {answer}, where {expected} was due");
            }
        }

        Assert.Empty(wrong);
    }

    // sftp-server counts them in four bytes from 0 on, so what a client does with a closed handle may be done to another file.
    [Fact(Timeout = 30_000)]
    public async Task The_handle_that_was_closed_last_is_given_out_next()
    {
        await using RawClient client = await RawClient.OpenAsync(SomeFiles());
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, await client.HandleAsync("file"));
        Assert.Equal(new byte[] { 0, 0, 0, 1 }, await client.ListAsync("folder"));
        Assert.Equal(new byte[] { 0, 0, 0, 2 }, await client.HandleAsync("none"));
        Assert.Equal(Ok, await client.TellAsync(Close, new byte[] { 0, 0, 0, 0 }));
        Assert.Equal(Ok, await client.TellAsync(Close, new byte[] { 0, 0, 0, 1 }));
        Assert.Equal(1, client.Peer.OpenHandles);
        Assert.Equal(new byte[] { 0, 0, 0, 1 }, await client.HandleAsync("file"));
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, await client.HandleAsync("file"));
        Assert.Equal(new byte[] { 0, 0, 0, 3 }, await client.HandleAsync("file"));
    }

    [Fact(Timeout = 30_000)]
    public async Task More_handles_than_the_limit_are_refused()
    {
        await using RawClient client = await RawClient.OpenAsync(SomeFiles());
        for (int i = 0; i < 1_018; i++)
        {
            await client.HandleAsync("file");
        }

        byte[] last = await client.ListAsync("folder");
        Assert.Equal(Failed, await client.TellAsync(Open, "file", ToRead, 0u));
        Assert.Equal(Failed, await client.TellAsync(OpenDir, "folder"));
        Assert.Equal(1_019, client.Peer.OpenHandles);
        Assert.Equal(Ok, await client.TellAsync(Close, last));
        await client.HandleAsync("file");
    }

    // The files outlive a session, and what one has open outlives its name.
    [Fact(Timeout = 30_000)]
    public async Task Sessions_share_the_files_and_nothing_else()
    {
        SftpPeerFiles files = SomeFiles();
        await using RawClient first = await RawClient.OpenAsync(files);
        await using RawClient second = await RawClient.OpenAsync(files);
        byte[] handle = await first.HandleAsync("file");
        Assert.Equal(0, second.Peer.OpenHandles);
        Assert.Equal(Failed, await second.TellAsync(Read, handle, 0ul, 9u));
        Assert.Equal(Ok, await second.TellAsync(Remove, "file"));
        Assert.Equal("hello"u8.ToArray(), StringOf(Data, await first.AskAsync(Read, handle, 0ul, 9u)));
        Assert.Null(files.Find("file"));
    }

    [Theory(Timeout = 30_000)]
    [InlineData("0022", "0644", "0755")]
    [InlineData("0000", "0666", "0777")]
    [InlineData("0077", "0600", "0700")]
    public async Task The_umask_takes_its_bits_from_what_is_new(string umask, string file, string directory)
    {
        var files = new SftpPeerFiles();
        await using RawClient client = await RawClient.OpenAsync(files, new SftpServerPeerOptions { Umask = Mode(umask) });
        await client.HandleAsync("file", ToWrite | Creating);
        Assert.Equal(Ok, await client.TellAsync(MkDir, "folder", 0u));
        Assert.Equal(Mode(file), files.Find("file")?.Permissions);
        Assert.Equal(Mode(directory), files.Find("folder")?.Permissions);
        Assert.Equal(Handle, (await client.AskAsync(Open, "all", ToWrite | Creating, 4u, 0x1FFu)).Type);
        Assert.Equal(Mode(directory), files.Find("all")?.Permissions);
        Assert.Equal(Ok, await client.TellAsync(SetStat, "all", 4u, 0x1FFu));
        Assert.Equal(Mode("0777"), files.Find("all")?.Permissions);
    }

    [Fact(Timeout = 30_000)]
    public async Task What_is_made_or_written_gets_the_time_of_the_server()
    {
        var clock = new ManualClock();
        DateTimeOffset start = clock.GetUtcNow();
        var files = new SftpPeerFiles();
        await using RawClient client = await RawClient.OpenAsync(files, new SftpServerPeerOptions { Time = clock });
        byte[] handle = await client.HandleAsync("file", ToWrite | Creating);
        Assert.Equal(Ok, await client.TellAsync(MkDir, "folder", 0u));
        Assert.Equal(Ok, await client.TellAsync(SymLink, "file", "link"));
        clock.Advance(TimeSpan.FromSeconds(90));
        Assert.Equal(Ok, await client.TellAsync(Write, handle, 0ul, "x"));
        Assert.Equal(start, files.Find("file")?.LastAccessTime);
        Assert.Equal(start.AddSeconds(90), files.Find("file")?.LastWriteTime);
        Assert.Equal(start, files.Find("folder")?.LastWriteTime);
        Assert.Equal(start, files.Find("link")?.LastWriteTime);
    }

    // A message has at most 262,144 bytes behind its length, and what a READ brings stays far enough below.
    [Fact(Timeout = 30_000)]
    public async Task The_longest_messages_go_through()
    {
        const int Longest = 262_144 - 25;
        var files = new SftpPeerFiles();
        await using RawClient client = await RawClient.OpenAsync(files);
        byte[] handle = await client.HandleAsync("big", ToRead | ToWrite | Creating);
        byte[] data = new byte[Longest];
        SftpPeerFiles.FillPattern(0, data);
        Assert.Equal(Ok, await client.TellAsync(Write, handle, 0ul, data));
        Assert.Equal(data, files.Read("big"));
        client.Calls.Clear();
        byte[] read = StringOf(Data, await client.AskAsync(Read, handle, 0ul, uint.MaxValue));
        Assert.Equal(261_120, read.Length);
        Assert.True(SftpPeerFiles.IsPattern(0, read));

        // As the packets of a channel would bring it.
        Assert.True(client.Calls.TrueForAll(static length => length is > 0 and <= 32_768), string.Join(' ', client.Calls));
    }

    [Theory(Timeout = 30_000)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(1_000)]
    public async Task It_does_not_matter_where_the_bytes_are_cut(int length)
    {
        var files = new SftpPeerFiles();
        await using RawClient client = await RawClient.ConnectAsync(files);
        byte[] handle = [0, 0, 0, 0];
        byte[] bytes =
        [
            .. Request(Init, 3),
            .. Request(Open, 1, "file", ToRead | ToWrite | Creating, 0u),
            .. Request(Write, 2, handle, 0ul, "hello"),
            .. Request(Write, 3, handle, 5ul, ""),
            .. Request(Read, 4, handle, 1ul, 3u),
            .. Request(Close, 5, handle),
        ];
        for (int i = 0; i < bytes.Length; i += length)
        {
            await client.SendAsync(bytes[i..Math.Min(i + length, bytes.Length)]);
        }

        Assert.Equal(Version, (await client.NextAsync()).Type);
        Assert.Equal(handle, StringOf(Handle, await client.NextAsync()));
        Assert.Equal(Ok, StatusOf(await client.NextAsync()));
        Assert.Equal(Ok, StatusOf(await client.NextAsync()));
        Assert.Equal("ell"u8.ToArray(), StringOf(Data, await client.NextAsync()));
        Message closed = await client.NextAsync();
        Assert.Equal((5u, Ok), (closed.Id, StatusOf(closed)));
        Assert.Equal("hello"u8, files.Read("file"));
    }

    // Each row has a session of its own, which it ends.
    [Fact(Timeout = 30_000)]
    public async Task A_client_that_breaks_the_protocol_is_dropped()
    {
        byte[] cut = Request(Write, 1, new byte[4], 0ul, "hello");
        cut[^6]++;
        (string What, bool IsGreeted, byte[] Bytes)[] rows =
        [
            ("something before INIT", false, Request(RealPath, 1, ".")),
            ("a length of 0", true, [0, 0, 0, 0]),
            ("a length that has no room for the id", true, [0, 0, 0, 4]),
            ("a length of 262,145", true, [0, 4, 0, 1]),
            ("a length of 4 GiB before INIT", false, [255, 255, 255, 255]),
            ("an OPEN without anything", true, Request(Open, 1)),
            ("an OPEN whose path is longer than the message", true, Request(Open, 1, 100u, 1u, 0u)),
            ("an OPEN without attributes", true, Request(Open, 1, "file", 1u)),
            ("a READ without a length", true, Request(Read, 1, new byte[4], 0ul)),
            ("a WRITE whose data is longer than the message", true, cut),
            ("attributes without the size they promise", true, Request(SetStat, 1, "file", 1u)),
            ("attributes with fewer pairs than they promise", true, Request(SetStat, 1, "file", 0x8000_0000u, 2u, "a", "b")),
            ("a RENAME with one path", true, Request(Rename, 1, "file")),
            ("a path with a NUL in the middle", true, Request(Stat, 1, "fi\0le")),
            ("an EXTENDED without a name", true, Request(Extended, 1)),
            ("a copy-data without a target", true, Request(Extended, 1, "copy-data", new byte[4], 0ul, 0ul)),
            ("ids that end in the middle", true, Request(Extended, 1, "users-groups-by-id@openssh.com", new byte[3], "")),
        ];
        List<string> wrong = [];
        foreach ((string what, bool isGreeted, byte[] bytes) in rows)
        {
            await using RawClient client = isGreeted
                ? await RawClient.OpenAsync(SomeFiles())
                : await RawClient.ConnectAsync(SomeFiles());
            await client.SendAsync(bytes);
            RemoteException? cause = client.End.IsCompleted ? await client.End : null;
            if (
                cause is not RemoteProtocolException
                || await Record.ExceptionAsync(() => client.Peer.Completion) != cause
                || await Record.ExceptionAsync(() => client.SendAsync(Request(Init, 3))) != cause
                || client.TryNext(out _)
            )
            {
                wrong.Add($"{what}: {cause?.Message ?? "nothing happened"}");
            }
        }

        Assert.Empty(wrong);
    }

    [Fact(Timeout = 30_000)]
    public async Task Requests_shows_what_was_asked_for()
    {
        await using RawClient client = await RawClient.OpenAsync(SomeFiles());
        byte[] file = await client.HandleAsync("file");
        byte[] copy = await client.NewAsync();
        await client.TellAsync(Read, file, 3ul, 100u);
        await client.TellAsync(Write, copy, 7ul, "hello");
        await client.TellAsync(Extended, "copy-data", file, 1ul, 2ul, copy, 3ul);
        await client.TellAsync(Rename, "none", "other");
        await client.TellAsync(SymLink, "target", "a link");
        await client.TellAsync(Close, file);
        await client.TellAsync(Read, file, 0ul, 1u);
        await client.TellAsync(Stat, new byte[] { (byte)'a', 0xFF, 0xC3, 0xA4 });
        await client.TellAsync(Extended, "x@example.com", 1u);
        IReadOnlyList<SftpPeerRequest> requests = client.Peer.Requests;
        Assert.Equal(
            [
                "Init",
                "Open file",
                "Open new",
                "Read file 3+100",
                "Write new 7+5",
                "copy-data file 1+2",
                "Rename none other",
                "SymLink target a link",
                "Close file",
                "Read 0+1",
                "Stat a\uDCFF\u00E4",
                "x@example.com",
            ],
            requests.Select(Describe)
        );
        Assert.Equal(3u, requests[0].Id);
        Assert.Equal(
            Enumerable.Range(1, 11).Select(static id => (uint)id),
            requests.Skip(1).Select(static request => request.Id)
        );

        // The bytes that a WRITE has brought are not kept.
        Assert.Equal(Pack(file, 3ul, 100u), requests[3].Body.ToArray());
        Assert.Equal([.. Pack(copy, 7ul), 0, 0, 0, 5], requests[4].Body.ToArray());

        static string Describe(SftpPeerRequest request)
        {
            string? range = request is { Offset: 0, Length: 0 }
                ? null
                : string.Create(CultureInfo.InvariantCulture, $"{request.Offset}+{request.Length}");
            string?[] parts = [request.Extension ?? request.Type.ToString(), request.Path, request.NewPath, range];
            return string.Join(' ', parts.Where(static part => part is not null));
        }
    }

    [Fact(Timeout = 30_000)]
    public async Task MostInFlight_counts_the_bytes_that_wait_for_an_answer()
    {
        var held = new TaskCompletionSource();
        var options = new SftpServerPeerOptions
        {
            Script = request =>
                request.Type is SftpMessageType.Read or SftpMessageType.Write
                    ? new SftpPeerAnswer(request.Serve()) { After = held.Task }
                    : null,
        };
        await using RawClient client = await RawClient.OpenAsync(SomeFiles(), options);
        byte[] handle = await client.HandleAsync("file", ToRead | ToWrite);
        Assert.Equal(0L, client.Peer.MostInFlight);
        await client.SendAsync(Request(Read, 1, handle, 0ul, 1_000u));
        await client.SendAsync(Request(Read, 2, handle, 0ul, 2_000u));
        await client.SendAsync(Request(Write, 3, handle, 0ul, new byte[300]));
        Assert.Equal(3_300L, client.Peer.MostInFlight);
        Assert.False(client.TryNext(out _));
        held.SetResult();
        for (int i = 0; i < 3; i++)
        {
            await client.NextAsync();
        }

        await client.AskAsync(Read, handle, 0ul, 3_300u);
        Assert.Equal(3_300L, client.Peer.MostInFlight);
        await client.AskAsync(Read, handle, 0ul, 3_301u);
        Assert.Equal(3_301L, client.Peer.MostInFlight);
    }

    // Without a loop of the server's own a test gets the answer before its call returns.
    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_answers_come_inside_the_call_or_from_a_loop(bool ownLoop)
    {
        await using RawClient client = await RawClient.OpenAsync(SomeFiles(), new SftpServerPeerOptions { OwnLoop = ownLoop });
        List<bool> inside = [];
        client.Heard = _ => inside.Add(_isCalling);
        _isCalling = true;
        Task asked = client.SendAsync(Request(RealPath, 1, "."));
        _isCalling = false;
        await asked;
        Assert.Equal(1u, (await client.NextAsync()).Id);
        _isCalling = true;
        client.Peer.Send(Request(Status, 2, 0u, "", ""));
        client.Peer.End(cause: null);
        _isCalling = false;
        Assert.Equal(2u, (await client.NextAsync()).Id);
        Assert.Null(await client.End.WaitAsync(Token));
        Assert.Equal([!ownLoop, !ownLoop], inside);
    }

    // A client sends its next request from inside the answer to the last one. No call of the sink runs within another.
    [Fact(Timeout = 30_000)]
    public async Task What_is_asked_inside_an_answer_is_answered_behind_it()
    {
        await using RawClient client = await RawClient.OpenAsync(SomeFiles());
        List<Task> sent = [];
        client.Heard = message =>
        {
            if (message.Id < 500)
            {
                sent.Add(client.SendAsync(Request(RealPath, message.Id + 1, ".")));
            }
        };
        await client.SendAsync(Request(RealPath, 1, "."));
        for (uint id = 1; id <= 500; id++)
        {
            Assert.Equal(id, (await client.NextAsync()).Id);
        }

        await Task.WhenAll(sent);
        Assert.Equal(1, client.MostCallsAtOnce);
    }

    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Callers_beside_one_another_are_all_answered_once(bool ownLoop)
    {
        await using RawClient client = await RawClient.OpenAsync(SomeFiles(), new SftpServerPeerOptions { OwnLoop = ownLoop });
        await Task.WhenAll(Enumerable.Range(1, 4).Select(caller => Task.Run(() => AskAsync((uint)caller * 1_000), Token)));
        List<uint> ids = [];
        while (ids.Count < 400)
        {
            ids.Add((await client.NextAsync()).Id);
        }

        Assert.Equal(
            Enumerable.Range(1, 4).SelectMany(static caller => Enumerable.Range(caller * 1_000, 100)),
            ids.Order().Select(static id => (int)id)
        );
        Assert.Equal(1, client.MostCallsAtOnce);

        async Task AskAsync(uint first)
        {
            for (uint id = first; id < first + 100; id++)
            {
                await client.SendAsync(Request(RealPath, id, "."));
            }
        }
    }

    [Fact(Timeout = 30_000)]
    public async Task A_script_answers_in_place_of_the_server_and_cuts_as_it_likes()
    {
        var options = new SftpServerPeerOptions
        {
            Script = static request =>
            {
                byte[] answer = Request(Attributes, request.Id, 0u);
                return request.Path == "missing"
                    ? new SftpPeerAnswer(answer.AsMemory(0, 3), answer.AsMemory(3, 6), answer.AsMemory(9))
                    : null;
            },
        };
        await using RawClient client = await RawClient.OpenAsync(SomeFiles(), options);
        client.Calls.Clear();
        Assert.Equal(Pack(0u), BodyOf(Attributes, await client.AskAsync(Stat, "missing")));
        Assert.Equal([3, 6, 4], client.Calls);
        Assert.Equal(NotThere, await client.TellAsync(Stat, "missing either"));
    }

    // Silence holds nobody up, and neither does an answer that waits.
    [Fact(Timeout = 30_000)]
    public async Task A_script_keeps_silent_or_answers_later()
    {
        var held = new TaskCompletionSource();
        var options = new SftpServerPeerOptions
        {
            Script = request =>
                request.Path switch
                {
                    "silent" => new SftpPeerAnswer(),
                    "late" => new SftpPeerAnswer(request.Serve()) { After = held.Task },
                    _ => null,
                },
        };
        var files = new SftpPeerFiles();
        await using RawClient client = await RawClient.OpenAsync(files, options);
        await client.SendAsync([
            .. Request(MkDir, 1, "silent", 0u),
            .. Request(MkDir, 2, "late", 0u),
            .. Request(MkDir, 3, "soon", 0u),
        ]);
        Assert.Equal(3u, (await client.NextAsync()).Id);
        Assert.False(client.TryNext(out _));

        // What is served at once is done at once, whenever the client hears of it. Nobody has served the first.
        Assert.Equal(["/home/user/late", "/home/user/soon"], files.Paths);
        held.SetException(new TimeoutException("However it ends."));
        Message late = await client.NextAsync();
        Assert.Equal((2u, Ok), (late.Id, StatusOf(late)));
        Assert.Equal(Ok, await client.TellAsync(RmDir, "late"));
        Assert.False(client.TryNext(out _));
    }

    [Fact(Timeout = 30_000)]
    public async Task What_a_script_has_served_is_done_once()
    {
        byte[]? own = null;
        SftpPeerRequest? served = null;
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type != SftpMessageType.MkDir)
                {
                    return null;
                }

                served = request;
                own = request.Serve();
                return new SftpPeerAnswer(SftpPeerMessages.Status(request.Id, SftpError.Failure, "No."));
            },
        };
        var files = new SftpPeerFiles();
        await using RawClient client = await RawClient.OpenAsync(files, options);
        Assert.Equal("4 No.", await client.TellAsync(MkDir, "new", 0u));
        Assert.Equal(SftpFileType.Directory, files.Find("new")?.Type);
        Assert.Equal(Request(Status, 1, 0u, "Success", ""), own);
        Assert.Throws<InvalidOperationException>(() => served!.Serve());
    }

    [Fact(Timeout = 30_000)]
    public async Task A_script_that_throws_ends_the_session()
    {
        var cut = new RemoteConnectionException("The cable was cut.", isTransient: true);
        foreach (Exception error in new Exception[] { cut, new TimeoutException("Too late.") })
        {
            var options = new SftpServerPeerOptions
            {
                Script = request =>
                {
                    if (request.Type == SftpMessageType.Stat)
                    {
                        throw error;
                    }

                    return null;
                },
            };
            await using RawClient client = await RawClient.OpenAsync(SomeFiles(), options);
            await client.SendAsync(Request(Stat, 1, "file"));
            RemoteException? cause = await client.End.WaitAsync(Token);
            Assert.Same(error, error is RemoteException ? cause : cause?.InnerException);
            Assert.Same(cause, await Record.ExceptionAsync(() => client.Peer.Completion));
        }
    }

    // As when a channel closes: what is on its way arrives first, and what the server had not begun with it never does.
    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task End_reaches_the_sink_behind_what_was_said(bool hasCause)
    {
        RemoteConnectionException? cause = hasCause
            ? new RemoteConnectionException("The cable was cut.", isTransient: true)
            : null;
        SftpServerPeer? peer = null;
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Path == "last")
                {
                    byte[] own = request.Serve();
                    peer!.Send(own);
                    peer.End(cause, new TerminalExit(3));
                }

                return null;
            },
        };
        var files = new SftpPeerFiles();
        await using RawClient client = await RawClient.OpenAsync(files, options);
        peer = client.Peer;
        await client.SendAsync([
            .. Request(MkDir, 1, "first", 0u),
            .. Request(MkDir, 2, "last", 0u),
            .. Request(MkDir, 3, "never", 0u),
        ]);
        Assert.Equal(1u, (await client.NextAsync()).Id);
        Assert.Equal(2u, (await client.NextAsync()).Id);
        Assert.Same(cause, await client.End.WaitAsync(Token));
        Assert.Equal(["/home/user/first", "/home/user/last"], files.Paths);
        Assert.Equal(4, peer.Requests.Count);

        // Nothing comes behind it.
        peer.Send([1]);
        peer.End(new RemoteProtocolException("Another cause."));
        Assert.Equal(1, client.Ends);
        Exception? refused = await Record.ExceptionAsync(() => client.SendAsync(Request(RealPath, 4, ".")));
        if (cause is null)
        {
            Assert.Equal(new TerminalExit(3), await peer.Completion);
            Assert.IsType<SshChannelException>(refused);
        }
        else
        {
            Assert.Same(cause, await Record.ExceptionAsync(() => peer.Completion));
            Assert.Same(cause, refused);
        }
    }

    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Nothing_reaches_the_sink_once_the_link_is_disposed(bool ownLoop)
    {
        await using RawClient client = await RawClient.OpenAsync(SomeFiles(), new SftpServerPeerOptions { OwnLoop = ownLoop });
        client.Calls.Clear();

        // From inside the first of three answers, as a session does that has found it malformed.
        Task disposed = Task.CompletedTask;
        client.Heard = _ => disposed = client.DisposeAsync().AsTask();
        await client.SendAsync([.. Request(RealPath, 1, "."), .. Request(RealPath, 2, "."), .. Request(RealPath, 3, ".")]);
        Assert.Equal(1u, (await client.NextAsync()).Id);
        await disposed;
        Assert.Equal(default, await client.Peer.Completion.WaitAsync(Token));
        client.Peer.Send([1, 2, 3]);
        client.Peer.End(new RemoteProtocolException("Too late."));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.SendAsync(Request(RealPath, 4, ".")));
        await client.DisposeAsync();
        Assert.Single(client.Calls);
        Assert.Equal(0, client.Ends);
    }

    [Fact(Timeout = 30_000)]
    public async Task Send_brings_any_bytes_in_a_call_of_their_own()
    {
        await using RawClient client = await RawClient.OpenAsync(SomeFiles());
        client.Calls.Clear();
        byte[] message = Request(Data, 77, new byte[40_000]);
        client.Peer.Send(message.AsSpan(0, 5));
        client.Peer.Send(message.AsSpan(5));
        Assert.Equal([5, 40_008], client.Calls);
        Assert.Equal(77u, (await client.NextAsync()).Id);
    }

    // Requests other than CLOSE overtake WRITEs that are open, and those run in any order. The answers keep theirs.
    [Fact(Timeout = 30_000)]
    public async Task With_WritesInParallel_the_writes_run_in_any_order()
    {
        List<string> served = [];
        var files = new SftpPeerFiles();
        var options = new SftpServerPeerOptions
        {
            Habits = SftpServerHabits.WritesInParallel,
            Script = request =>
            {
                served.Add(request.Type == SftpMessageType.Write ? $"Write {request.Offset}" : $"{request.Type}");
                return null;
            },
        };
        await using RawClient client = await RawClient.OpenAsync(files, options);
        byte[] handle = await client.HandleAsync("file", ToWrite | Creating);
        await client.SendAsync([
            .. Enumerable.Range(0, 6).SelectMany(i => Request(Write, (uint)i, handle, (ulong)i, $"{i}")),
            .. Request(FStat, 6, handle),
            .. Request(RealPath, 7, "."),
            .. Request(Close, 8, handle),
            .. Request(RealPath, 9, "."),
        ]);
        for (uint id = 0; id < 10; id++)
        {
            Assert.Equal(id, (await client.NextAsync()).Id);
        }

        string[] writes = [.. Enumerable.Range(0, 6).Select(static i => $"Write {i}")];
        Assert.Equal(["Init", "Open", "FStat", "RealPath"], served.Take(4));
        Assert.Equal(writes, served.Skip(4).Take(6).Order(StringComparer.Ordinal));
        Assert.NotEqual(writes, [.. served.Skip(4).Take(6)]);
        Assert.Equal(["Close", "RealPath"], served.Skip(10));
        Assert.Equal("012345"u8, files.Read("file"));
    }

    [Fact(Timeout = 30_000)]
    public async Task With_AnswersOvertake_the_answers_come_in_another_order()
    {
        var options = new SftpServerPeerOptions { Habits = SftpServerHabits.AnswersOvertake };
        await using RawClient client = await RawClient.OpenAsync(SomeFiles(), options);
        await client.SendAsync([.. Enumerable.Range(1, 8).SelectMany(static id => Request(RealPath, (uint)id, "."))]);
        List<uint> ids = [];
        for (int i = 0; i < 8; i++)
        {
            ids.Add((await client.NextAsync()).Id);
        }

        uint[] asked = [1, 2, 3, 4, 5, 6, 7, 8];
        Assert.Equal(asked, ids.Order());
        Assert.NotEqual(asked, [.. ids]);

        // One that nobody follows is answered all the same.
        Assert.Equal(NotThere, await client.TellAsync(Stat, "missing"));
    }

    // The code without the habit and with it.
    [Fact(Timeout = 30_000)]
    public async Task With_CodesAboveEight_what_is_there_has_a_number_of_its_own()
    {
        const string There = "11 File already exists";
        (string What, string Expected, Func<RawClient, Task<string>> Ask)[] rows =
        [
            ("MKDIR", There, c => c.TellAsync(MkDir, "folder", 0u)),
            ("OPEN", There, c => c.TellAsync(Open, "file", ToWrite | Creating | Exclusively, 0u)),
            ("SYMLINK", There, c => c.TellAsync(SymLink, "file", "none")),
            ("RENAME of a file", There, c => c.TellAsync(Rename, "file", "none")),
            ("RENAME of a directory", There, c => c.TellAsync(Rename, "folder", "empty")),
            ("hardlink", There, c => c.TellAsync(Extended, "hardlink@openssh.com", "file", "none")),
            ("RMDIR", Failed, c => c.TellAsync(RmDir, "folder")),
            ("REMOVE", Failed, c => c.TellAsync(Remove, "folder")),
        ];
        List<string> wrong = [];
        foreach ((string what, string expected, Func<RawClient, Task<string>> ask) in rows)
        {
            await using RawClient plain = await RawClient.OpenAsync(SomeFiles());
            await using RawClient client = await RawClient.OpenAsync(
                SomeFiles(),
                new SftpServerPeerOptions { Habits = SftpServerHabits.CodesAboveEight }
            );
            (string, string) answers = (await ask(plain), await ask(client));
            if (answers != (Failed, expected))
            {
                wrong.Add($"{what}: {answers}");
            }
        }

        Assert.Empty(wrong);
    }

    [Fact(Timeout = 30_000)]
    public async Task Each_other_habit_changes_what_it_names()
    {
        SftpPeerFiles files = SomeFiles();
        files.AddPattern("big", 200_000);
        await using RawClient appending = await RawClient.OpenAsync(files, With(SftpServerHabits.IgnoresAppend));
        byte[] log = await appending.HandleAsync("file", ToWrite | ToAppend);
        Assert.Equal(Ok, await appending.TellAsync(Write, log, 0ul, "J"));
        Assert.Equal("Jello"u8, files.Read("file"));

        await using RawClient renaming = await RawClient.OpenAsync(files, With(SftpServerHabits.RenameReplaces));
        Assert.Equal(Ok, await renaming.TellAsync(Rename, "file", "none"));
        Assert.Equal("Jello"u8, files.Read("none"));
        Assert.Null(files.Find("file"));

        await using RawClient copying = await RawClient.OpenAsync(files, With(SftpServerHabits.CopyDataNeverEnds));
        byte[] source = await copying.HandleAsync("none");
        byte[] target = await copying.NewAsync();
        Assert.Equal(Ok, await copying.TellAsync(Extended, "copy-data", source, 0ul, 200_000ul, target, 0ul));
        Assert.Equal("Jello"u8, files.Read("new"));
        Assert.Equal(Ok, await copying.TellAsync(Extended, "copy-data", source, 5ul, 1ul, target, 5ul));
        Assert.Equal(Ok, await copying.TellAsync(Extended, "copy-data", source, 500ul, 0ul, target, 5ul));
        Assert.Equal("Jello"u8, files.Read("new"));

        await using RawClient reading = await RawClient.OpenAsync(files, With(SftpServerHabits.ShortAnswers));
        byte[] big = await reading.HandleAsync("big");
        Assert.Equal(65_536, StringOf(Data, await reading.AskAsync(Read, big, 0ul, 261_120u)).Length);
        Assert.Equal(65_536, StringOf(Data, await reading.AskAsync(Read, big, 65_536ul, 65_537u)).Length);
        Assert.Equal(1_000, StringOf(Data, await reading.AskAsync(Read, big, 0ul, 1_000u)).Length);

        await using RawClient linking = await RawClient.OpenAsync(files, With(SftpServerHabits.DraftSymlinkOrder));
        Assert.Equal(Ok, await linking.TellAsync(SymLink, "the link", "its target"));
        Assert.Equal(
            Pack(1u, "its target", "its target", 0u),
            BodyOf(Names, await linking.AskAsync(ReadLink, "/home/user/the link"))
        );

        static SftpServerPeerOptions With(SftpServerHabits habits) => new() { Habits = habits };
    }

    [Fact(Timeout = 30_000)]
    public async Task With_NoPermissions_nothing_says_what_it_is()
    {
        SftpPeerFiles files = SomeFiles();
        files.AddFile("box/file", "hello"u8);
        await using RawClient client = await RawClient.OpenAsync(
            files,
            new SftpServerPeerOptions { Habits = SftpServerHabits.NoPermissions }
        );
        byte[] expected = Pack(0xBu, 5ul, 1000u, 1000u, Added, Added);
        Assert.Equal(expected, BodyOf(Attributes, await client.AskAsync(Stat, "box/file")));
        Assert.Equal(expected, BodyOf(Attributes, await client.AskAsync(LStat, "box/file")));
        Assert.Equal(expected, BodyOf(Attributes, await client.AskAsync(FStat, await client.HandleAsync("box/file"))));
        List<ListedName> listed = NamesIn(await client.AskAsync(ReadDir, await client.ListAsync("box")));
        Assert.Equal(expected, listed.Single(static name => name.Name == "file").Attributes);
    }

    [Fact(Timeout = 30_000)]
    public async Task With_IgnoresPermissions_what_is_new_has_those_of_the_server()
    {
        var files = new SftpPeerFiles();
        await using RawClient client = await RawClient.OpenAsync(
            files,
            new SftpServerPeerOptions { Habits = SftpServerHabits.IgnoresPermissions }
        );
        Assert.Equal(Handle, (await client.AskAsync(Open, "file", ToWrite | Creating, 4u, 0x180u)).Type);
        Assert.Equal(Ok, await client.TellAsync(MkDir, "folder", 4u, 0x1C0u));
        Assert.Equal(Mode("0644"), files.Find("file")?.Permissions);
        Assert.Equal(Mode("0755"), files.Find("folder")?.Permissions);
        Assert.Equal(Ok, await client.TellAsync(SetStat, "file", 4u, 0x180u));
        Assert.Equal(Mode("0600"), files.Find("file")?.Permissions);
    }

    // Eight bytes a block, the block's number and one more times 0x9E3779B97F4A7C15, the low byte first.
    [Fact(Timeout = 30_000)]
    public async Task The_bytes_of_a_pattern_follow_from_their_offset()
    {
        const long Length = (1L << 40) + 8;
        var files = new SftpPeerFiles();
        files.AddPattern("huge", Length);
        await using RawClient client = await RawClient.OpenAsync(files);
        byte[] handle = await client.HandleAsync("huge");
        Assert.Equal(Length, files.Find("huge")?.Length);
        Assert.Equal("157C4A7FB979379E2AF894FE72F36E3C", await ReadAsync(0, 16));
        Assert.Equal("79379E2A", await ReadAsync(5, 4));
        Assert.Equal("824FE9157C4A7F59", await ReadAsync((1L << 40) - 3, 8));
        Assert.Equal("157C4A7F59FC8687", await ReadAsync(1L << 40, 100));

        // In pieces of any size, too, and one wrong byte shows wherever it is.
        byte[] whole = new byte[3_000];
        SftpPeerFiles.FillPattern(0, whole);
        for (int offset = 0; offset < 20; offset++)
        {
            byte[] piece = new byte[2_100 + offset];
            SftpPeerFiles.FillPattern(offset, piece);
            Assert.Equal(whole[offset..(offset + piece.Length)], piece);
            Assert.True(SftpPeerFiles.IsPattern(offset, piece));
            piece[offset * 105] ^= 1;
            Assert.False(SftpPeerFiles.IsPattern(offset, piece));
        }

        async Task<string> ReadAsync(long offset, uint length) =>
            Convert.ToHexString(StringOf(Data, await client.AskAsync(Read, handle, (ulong)offset, length)));
    }

    // For files that are larger than a test's memory: nothing is kept, and yet no wrong byte gets by.
    [Fact(Timeout = 30_000)]
    public async Task With_KeepsNothing_only_the_bytes_of_the_pattern_can_be_written()
    {
        const long Start = 1L << 40;
        var files = new SftpPeerFiles();
        await using RawClient client = await RawClient.OpenAsync(files, new SftpServerPeerOptions { KeepsNothing = true });
        byte[] handle = await client.HandleAsync("huge", ToRead | ToWrite | Creating);
        byte[] piece = new byte[10_000];
        SftpPeerFiles.FillPattern(Start, piece);
        Assert.Equal(Ok, await client.TellAsync(Write, handle, (ulong)Start, piece));
        string wrong = await client.TellAsync(Write, handle, (ulong)Start + 1, piece);
        Assert.StartsWith("4 ", wrong, StringComparison.Ordinal);
        Assert.Contains("1099511627777", wrong, StringComparison.Ordinal);
        piece[9_999]++;
        Assert.StartsWith("4 ", await client.TellAsync(Write, handle, (ulong)Start, piece), StringComparison.Ordinal);
        SftpPeerFiles.FillPattern(long.MaxValue - 1_000, piece);
        Assert.StartsWith("4 ", await client.TellAsync(Write, handle, TooFar - 1_001, piece), StringComparison.Ordinal);
        Assert.Equal(Start + 10_000, files.Find("huge")?.Length);

        // What was written reads as the pattern, and what never was as zeros.
        Assert.True(
            SftpPeerFiles.IsPattern(Start + 7, StringOf(Data, await client.AskAsync(Read, handle, (ulong)Start + 7, 5_000u)))
        );
        Assert.Equal(new byte[8], StringOf(Data, await client.AskAsync(Read, handle, (ulong)Start - 8, 8u)));
    }

    [Fact]
    public void What_a_test_adds_is_found_again()
    {
        var files = new SftpPeerFiles();
        Assert.Empty(files.Paths);
        files.AddFile("b/inner", "in"u8);
        files.AddLink("a", "b");
        files.AddFile("/etc/hosts", "x"u8, Mode("0600"), DateTimeOffset.UnixEpoch.AddSeconds(9.5));
        files.AddDirectory("/home/user/empty", Mode("0700"));
        string[] paths = ["/etc", "/etc/hosts", "/home/user/a", "/home/user/b", "/home/user/b/inner", "/home/user/empty"];
        Assert.Equal(paths, files.Paths);
        Assert.Equal(
            new SftpAttributes
            {
                Type = SftpFileType.File,
                Length = 2,
                UserId = 1000,
                GroupId = 1000,
                Permissions = Mode("0644"),
                LastAccessTime = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero),
                LastWriteTime = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero),
            },
            files.Find("b/inner")
        );
        Assert.Equal(Mode("0600"), files.Find("/etc/hosts")?.Permissions);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddSeconds(9), files.Find("/etc/hosts")?.LastWriteTime);
        Assert.Equal(Mode("0755"), files.Find("b")?.Permissions);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(Added), files.Find("b")?.LastWriteTime);
        Assert.Equal(Mode("0700"), files.Find("empty")?.Permissions);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(Added), files.Find("empty")?.LastWriteTime);

        // Find looks at a link, and Read at what it leads to.
        Assert.Equal(SftpFileType.SymbolicLink, files.Find("a")?.Type);
        Assert.Equal("in"u8, files.Read("a/inner"));
        Assert.Null(files.Find("missing"));
        Assert.Null(files.Find("b/inner/x"));
        Assert.Throws<FileNotFoundException>(() => files.Read("missing"));
        Assert.Throws<FileNotFoundException>(() => files.Read("b"));
    }

    [Fact]
    public void What_a_test_adds_takes_the_place_of_what_was_there()
    {
        var files = new SftpPeerFiles();
        files.AddFile("file", "a long content"u8, Mode("0600"));
        files.AddFile("file", "short"u8);
        Assert.Equal("short"u8, files.Read("file"));
        Assert.Equal(Mode("0644"), files.Find("file")?.Permissions);
        files.AddPattern("file", 9);
        Assert.True(SftpPeerFiles.IsPattern(0, files.Read("file")));
        files.AddLink("file", "elsewhere");
        Assert.Equal(SftpFileType.SymbolicLink, files.Find("file")?.Type);

        // A file under the name of a link is no longer one, wherever that led.
        files.AddFile("file", "short"u8);
        Assert.Equal(["/home/user/file"], files.Paths);
        files.AddFile("folder/inner", []);
        Assert.Throws<ArgumentException>(() => files.AddFile("folder", []));
        Assert.Throws<ArgumentException>(() => files.AddDirectory("file"));
        Assert.True(files.Remove("folder"));
        Assert.True(files.Remove("file"));
        Assert.False(files.Remove("file"));
        Assert.Empty(files.Paths);
    }

    [Fact(Timeout = 30_000)]
    public async Task ConnectAsync_opens_a_client_over_the_server()
    {
        var files = new SftpPeerFiles();
        files.AddFile("file", "hello"u8);
        (SftpClient client, SftpServerPeer peer) = await SftpServerPeer.ConnectAsync(files);
        await using (client)
        {
            Assert.Equal(new SftpServerPeerOptions().Extensions, client.Extensions);
            Assert.Equal("/home/user", await client.GetRealPathAsync(".", Token));
            Assert.Equal(5L, (await client.GetAttributesAsync("file", cancellationToken: Token)).Length);
            Assert.Equal(new RemoteEndpoint("peer.test", 22), client.Session.Settings.Endpoint);
            Assert.Equal(SftpMessageType.Init, peer.Requests[0].Type);
        }

        Assert.Equal(default, await peer.Completion.WaitAsync(Token));
        var settings = new SftpSessionSettings(null, "SSH-2.0-Other", RemoteLimits.Default, null, new ManualClock());
        (SftpClient other, _) = await SftpServerPeer.ConnectAsync(files, options: null, settings);
        await using (other)
        {
            Assert.Same(settings, other.Session.Settings);
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SftpServerPeer.Open(files)(new RawClient(), new CancellationToken(canceled: true))
        );
    }

    // By the name of the server a client knows in which order it reads a SYMLINK.
    [Theory(Timeout = 30_000)]
    [InlineData(false, "OpenSSH")]
    [InlineData(true, "AsyncSSH")]
    public async Task ConnectAsync_gives_the_server_the_name_that_goes_with_its_habits(bool readsLinkFirst, string name)
    {
        var files = new SftpPeerFiles();
        var options = new SftpServerPeerOptions
        {
            Habits = readsLinkFirst ? SftpServerHabits.DraftSymlinkOrder : SftpServerHabits.None,
        };
        (SftpClient client, _) = await SftpServerPeer.ConnectAsync(files, options);
        await using (client)
        {
            Assert.Contains(name, client.Session.Settings.ServerIdentification, StringComparison.Ordinal);
            await client.CreateSymbolicLinkAsync("the link", "its target", Token);
            Assert.Equal(["/home/user/the link"], files.Paths);
            Assert.Equal("its target", await client.ReadSymbolicLinkAsync("the link", Token));
        }
    }

    [Fact(Timeout = 30_000)]
    public async Task ServeAsync_is_the_sftp_subsystem_of_an_SSH_server()
    {
        const uint Piece = 250_000;
        var files = new SftpPeerFiles();
        files.AddPattern("big", 4L * Piece);
        await using var server = new SshServerPeer(
            new SshServerPeerOptions { Program = session => SftpServerPeer.ServeAsync(session, files) }
        );
        await using SshConnection connection = await SshFace.ConnectAsync(server);
        await using SshSubsystem subsystem = await connection.OpenSubsystemAsync("sftp", Token);
        await using RawClient client = RawClient.Over(subsystem.Stream, subsystem.Stream, subsystem.Completion);
        await client.SendAsync(Request(Init, 3));
        Assert.Equal(Version, (await client.NextAsync()).Type);
        byte[] handle = await client.HandleAsync("big");

        // More at a time than a channel's window and its packets have room for.
        for (uint i = 0; i < 4; i++)
        {
            await client.SendAsync(Request(Read, i, handle, (ulong)i * Piece, Piece));
        }

        for (uint i = 0; i < 4; i++)
        {
            Message answer = await client.NextAsync();
            byte[] data = StringOf(Data, answer);
            Assert.Equal((i, (int)Piece), (answer.Id, data.Length));
            Assert.True(SftpPeerFiles.IsPattern((long)i * Piece, data));
        }

        Assert.False(server.Completion.IsCompleted);
    }

    [Fact(Timeout = 30_000)]
    public async Task ServeAsync_ends_the_connection_of_a_client_that_breaks_the_protocol()
    {
        var files = new SftpPeerFiles();
        await using var server = new SshServerPeer(
            new SshServerPeerOptions { Program = session => SftpServerPeer.ServeAsync(session, files) }
        );
        await using SshConnection connection = await SshFace.ConnectAsync(server);
        await using SshSubsystem subsystem = await connection.OpenSubsystemAsync("sftp", Token);
        await using RawClient client = RawClient.Over(subsystem.Stream, subsystem.Stream, subsystem.Completion);
        await client.SendAsync(Request(RealPath, 1, "."));
        RemoteProtocolException breach = await Assert.ThrowsAsync<RemoteProtocolException>(() =>
            server.Completion.WaitAsync(Token)
        );
        Assert.Contains("INIT", breach.Message, StringComparison.Ordinal);
        Assert.NotNull(await client.End.WaitAsync(Token));
    }

    // A server that takes four bytes at a time gets the messages whole and in their order.
    [Fact(Timeout = 30_000)]
    public async Task A_stream_link_writes_in_the_order_of_the_calls()
    {
        var toServer = new MemoryDuplex(capacity: 4);
        Task<TerminalExit> never = new TaskCompletionSource<TerminalExit>().Task;
        await using RawClient client = RawClient.Over(toServer.First, new MemoryDuplex().First, never);
        Task[] writes =
        [
            client.SendAsync([.. "first, "u8]),
            client.SendAsync([.. "second, "u8]),
            client.SendAsync([.. "third"u8]),
        ];
        Assert.False(writes[0].IsCompleted);
        byte[] read = new byte[20];
        await toServer.Second.ReadExactlyAsync(read, Token);
        await Task.WhenAll(writes).WaitAsync(Token);
        Assert.Equal("first, second, third"u8, read);

        // A server that has gone is told from then on.
        await toServer.Second.DisposeAsync();
        await Assert.ThrowsAsync<IOException>(() => client.SendAsync([1]));
        await Assert.ThrowsAsync<IOException>(() => client.SendAsync([1]));
    }

    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_stream_link_hears_the_server_to_its_end(bool fails)
    {
        var fromServer = new MemoryDuplex();
        var exit = new TaskCompletionSource<TerminalExit>();
        await using RawClient client = RawClient.Over(new MemoryDuplex().First, fromServer.First, exit.Task);
        Assert.Same(exit.Task, client.Link.Completion);
        await fromServer.Second.WriteAsync(Request(Data, 7, new byte[100_000]), Token);
        Assert.Equal(100_000, StringOf(Data, await client.NextAsync()).Length);
        var error = new IOException("The pipe is broken.");
        if (fails)
        {
            fromServer.Second.BreakWriting(error);
            RemoteException? cause = await client.End.WaitAsync(Token);
            Assert.Same(error, Assert.IsType<RemoteConnectionException>(cause).InnerException);
        }
        else
        {
            fromServer.Second.EndWriting();
            Assert.Null(await client.End.WaitAsync(Token));
        }
    }

    // The server ends by the end of its input, and it does not hang on answers that nobody wants any more.
    [Fact(Timeout = 30_000)]
    public async Task Disposing_a_stream_link_ends_the_servers_input_and_reads_on()
    {
        var toServer = new MemoryDuplex(capacity: 4);
        var fromServer = new MemoryDuplex(capacity: 4);
        RawClient client = RawClient.Over(toServer.First, fromServer.First, Task.FromResult(new TerminalExit(0)));
        Task write = client.SendAsync([.. "hello"u8]);
        await client.DisposeAsync();
        await client.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.SendAsync([1]));
        await fromServer.Second.WriteAsync(new byte[1_000], Token);
        fromServer.Second.EndWriting();
        Assert.False(write.IsCompleted);
        byte[] read = new byte[5];
        await toServer.Second.ReadExactlyAsync(read, Token);
        Assert.Equal("hello"u8, read);
        Assert.Equal(0, await toServer.Second.ReadAsync(read, Token));
        await write;
        Assert.Empty(client.Calls);
        Assert.Equal(0, client.Ends);
    }

    // What the tables above are about: each kind of thing, and what the user may not touch.
    private static SftpPeerFiles SomeFiles()
    {
        var files = new SftpPeerFiles();
        files.AddFile("file", "hello"u8);
        files.AddFile("none", []);
        files.AddFile("folder/inner", []);
        files.AddDirectory("empty");
        files.AddLink("link", "file");
        files.AddLink("way", "folder");
        files.AddLink("lost", "nowhere");
        files.AddLink("loop", "loop");
        files.AddFile("private", "x"u8, UnixFileMode.None);
        files.AddFile("closed/inner", []);
        files.AddDirectory("closed", UnixFileMode.None);
        files.AddFile("fixed/inner", []);
        files.AddDirectory("fixed", Mode("0555"));
        return files;
    }

    private static UnixFileMode Mode(string octal) => (UnixFileMode)Convert.ToInt32(octal, 8);

    // The fields of a message: a uint32, a uint64, and a string as text or as bytes, with its length in front.
    private static byte[] Pack(params object[] fields)
    {
        using var body = new WireBuffer();
        foreach (object field in fields)
        {
            switch (field)
            {
                case uint number:
                    body.WriteUInt32(number);
                    break;
                case ulong number:
                    body.WriteUInt64(number);
                    break;
                case string text:
                    body.WriteText(text);
                    break;
                case byte[] bytes:
                    body.WriteString(bytes);
                    break;
                default:
                    throw new ArgumentException($"No message has a {field.GetType().Name}.", nameof(fields));
            }
        }

        return body.Span.ToArray();
    }

    // A whole message. Of an INIT the id is the version.
    private static byte[] Request(byte type, uint id, params object[] fields)
    {
        byte[] body = Pack(fields);
        byte[] message = new byte[9 + body.Length];
        BinaryPrimitives.WriteUInt32BigEndian(message, (uint)(5 + body.Length));
        message[4] = type;
        BinaryPrimitives.WriteUInt32BigEndian(message.AsSpan(5), id);
        body.CopyTo(message, 9);
        return message;
    }

    // The code of a STATUS and what is said about it.
    private static string StatusOf(Message answer)
    {
        if (answer.Type != Status)
        {
            return $"a message of type {answer.Type}";
        }

        var reader = new WireReader(answer.Body, "The STATUS");
        string status = $"{reader.ReadUInt32()} {reader.ReadText()}";
        Assert.Equal("", reader.ReadText());
        reader.ExpectEnd();
        return status;
    }

    private static byte[] BodyOf(byte type, Message answer)
    {
        Assert.True(answer.Type == type, $"Type {type} was due, and there came {StatusOf(answer)}.");
        return answer.Body;
    }

    // What a HANDLE or a DATA brings.
    private static byte[] StringOf(byte type, Message answer)
    {
        var reader = new WireReader(BodyOf(type, answer), "The answer");
        byte[] value = reader.ReadString().ToArray();
        reader.ExpectEnd();
        return value;
    }

    // Each extension of a VERSION with its version.
    private static string[] AnnouncedBy(Message version)
    {
        var reader = new WireReader(BodyOf(Version, version), "The VERSION");
        List<string> announced = [];
        while (!reader.End)
        {
            announced.Add($"{reader.ReadText()} {reader.ReadText()}");
        }

        return [.. announced];
    }

    private static List<ListedName> NamesIn(Message answer)
    {
        var reader = new WireReader(BodyOf(Names, answer), "The NAME");
        List<ListedName> names = [];
        for (uint left = reader.ReadUInt32(); left > 0; left--)
        {
            string name = reader.ReadText();
            string longName = reader.ReadText();
            uint flags = reader.ReadUInt32();
            int length =
                ((flags & 1) != 0 ? 8 : 0) + ((flags & 2) != 0 ? 8 : 0) + ((flags & 4) != 0 ? 4 : 0) + ((flags & 8) != 0 ? 8 : 0);
            names.Add(new ListedName(name, longName, [.. Pack(flags), .. reader.ReadBytes(length)]));
        }

        reader.ExpectEnd();
        return names;
    }

    private readonly record struct Message(byte Type, uint Id, byte[] Body);

    private sealed record ListedName(string Name, string LongName, byte[] Attributes);

    // A client by hand: it sends what it is given and cuts what comes into messages.
    private sealed class RawClient : IRemoteByteSink, IAsyncDisposable
    {
        private readonly Channel<Message> _messages = Channel.CreateUnbounded<Message>();
        private readonly TaskCompletionSource<RemoteException?> _end = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly List<byte> _rest = [];
        private ISftpLink? _link;
        private SftpServerPeer? _peer;
        private uint _lastId;
        private int _callsNow;

        public ISftpLink Link => _link!;

        public SftpServerPeer Peer => _peer!;

        // Sees each message inside the call that brought its end.
        public Action<Message>? Heard { get; set; }

        // How many bytes each call has brought. The server makes them one after the other.
        public List<int> Calls { get; } = [];

        public int MostCallsAtOnce { get; private set; }

        // With what the server has ended the session, and how often.
        public Task<RemoteException?> End => _end.Task;

        public int Ends { get; private set; }

        public static async Task<RawClient> ConnectAsync(SftpPeerFiles files, SftpServerPeerOptions? options = null)
        {
            var client = new RawClient();
            client._link = await SftpServerPeer.Open(files, options, peer => client._peer = peer)(client, Token);
            return client;
        }

        // Past INIT.
        public static async Task<RawClient> OpenAsync(SftpPeerFiles files, SftpServerPeerOptions? options = null)
        {
            RawClient client = await ConnectAsync(files, options);
            await client.SendAsync(Request(Init, 3));
            Assert.Equal(Version, (await client.NextAsync()).Type);
            return client;
        }

        public static RawClient Over(Stream toServer, Stream fromServer, Task<TerminalExit> completion)
        {
            var client = new RawClient();
            client._link = new SftpStreamLink(client, toServer, fromServer, completion);
            return client;
        }

        public Task SendAsync(byte[] bytes) => Link.WriteAsync(bytes).AsTask();

        public Task<Message> NextAsync() => _messages.Reader.ReadAsync(Token).AsTask();

        public bool TryNext(out Message message) => _messages.Reader.TryRead(out message);

        // The answer has to be the next message.
        public async Task<Message> AskAsync(byte type, params object[] fields)
        {
            uint id = ++_lastId;
            await SendAsync(Request(type, id, fields));
            Message answer = await NextAsync();
            Assert.Equal(id, answer.Id);
            return answer;
        }

        public async Task<string> TellAsync(byte type, params object[] fields) => StatusOf(await AskAsync(type, fields));

        public async Task<byte[]> HandleAsync(string path, uint flags = ToRead) =>
            StringOf(Handle, await AskAsync(Open, path, flags, 0u));

        public async Task<byte[]> ListAsync(string path) => StringOf(Handle, await AskAsync(OpenDir, path));

        public Task<byte[]> ToWriteAsync() => HandleAsync("file", ToWrite);

        public Task<byte[]> NewAsync() => HandleAsync("new", ToWrite | Creating);

        public async Task<byte[]> ClosedAsync()
        {
            byte[] handle = await HandleAsync("file");
            Assert.Equal(Ok, await TellAsync(Close, handle));
            return handle;
        }

        public ValueTask DisposeAsync() => Link.DisposeAsync();

        public void OnData(ReadOnlySpan<byte> data)
        {
            MostCallsAtOnce = Math.Max(MostCallsAtOnce, Interlocked.Increment(ref _callsNow));
            Calls.Add(data.Length);
            _rest.AddRange(data);
            while (TakeMessage() is { } message)
            {
                Heard?.Invoke(message);
                _messages.Writer.TryWrite(message);
            }

            Interlocked.Decrement(ref _callsNow);
        }

        public void OnEnd(RemoteException? cause)
        {
            Ends++;
            _end.TrySetResult(cause);
            _messages.Writer.TryComplete();
        }

        private Message? TakeMessage()
        {
            ReadOnlySpan<byte> bytes = CollectionsMarshal.AsSpan(_rest);
            if (bytes.Length < 9)
            {
                return null;
            }

            int end = 4 + (int)BinaryPrimitives.ReadUInt32BigEndian(bytes);
            if (bytes.Length < end)
            {
                return null;
            }

            var message = new Message(bytes[4], BinaryPrimitives.ReadUInt32BigEndian(bytes[5..]), bytes[9..end].ToArray());
            _rest.RemoveRange(0, end);
            return message;
        }
    }
}
