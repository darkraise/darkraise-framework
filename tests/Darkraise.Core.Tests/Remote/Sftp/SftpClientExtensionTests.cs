using System.Globalization;
using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sftp;

// What the client does by the extensions, and what becomes of it with a server that lacks one. How a rename does without is in
// SftpClientRenameTests.
internal sealed class SftpClientExtensionTests
{
    private const string ExpandPath = "expand-path@openssh.com";
    private const string HomeDirectory = "home-directory";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // An extension that is announced and then unknown counts as missing too, for the one call.
    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Without_an_extension_a_member_gives_null_or_says_so(bool isAnnounced)
    {
        var files = new SftpPeerFiles();
        files.AddFile("/home/user/a", "a"u8);
        SftpServerPeerOptions options = SftpFace.Without(
            isAnnounced ? SftpExtensions.None : SftpFace.AllExtensions,
            script: static request =>
                request.Type == SftpMessageType.Extended && !SftpFace.IsOpening(request)
                    ? request.Refuse(SftpError.OperationUnsupported)
                    : null
        );
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpClient client = pair.Client;
        Assert.Null(await client.TryGetVolumeAsync("a", Token));
        Assert.Null(await client.TryGetOwnerNamesAsync([1000], [1000], Token));
        Assert.Null(await client.TryGetHomeDirectoryAsync("anna", Token));

        DateTimeOffset time = DateTimeOffset.UnixEpoch;
        (string Path, Func<Task> Call)[] calls =
        [
            ("b", () => client.CreateHardLinkAsync("b", "a", Token)),
            ("a", () => client.SetPermissionsAsync("a", UnixFileMode.UserRead, followLinks: false, Token)),
            ("a", () => client.SetOwnerAsync("a", 1, 2, followLinks: false, Token)),
            ("a", () => client.SetTimesAsync("a", time, time, followLinks: false, Token)),
            ("~anna", () => client.GetRealPathAsync("~anna", Token)),
            ("~anna/a", () => client.GetRealPathAsync("~anna/a", Token)),
        ];
        foreach ((string path, Func<Task> call) in calls)
        {
            SftpException missing = await Assert.ThrowsAsync<SftpException>(call);
            Assert.Equal(SftpError.OperationUnsupported, missing.Reason);
            Assert.Equal(path, missing.Path);
            Assert.Contains($"\"{path}\"", missing.Message, StringComparison.Ordinal);
        }

        // A server that did not announce them is not even asked.
        Assert.Equal(isAnnounced, pair.Asked.Length > 0);
        Assert.Equal("/home/user", await client.TryGetHomeDirectoryAsync(cancellationToken: Token));
        Assert.Equal(["/home/user/a"], files.Paths.ToArray());
    }

    // The server counts in pieces of the second length, not of the first.
    [Fact(Timeout = 30_000)]
    public async Task A_volume_comes_in_bytes()
    {
        ulong[] numbers = [4_096, 1_024, 1_000, 500, 400, 100, 60, 50, 7, 1, 255];
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Extension != "statvfs@openssh.com" || request.Path != "/srv")
                {
                    return null;
                }

                using var body = new WireBuffer();
                foreach (ulong number in numbers)
                {
                    body.WriteUInt64(number);
                }

                return Reply(request, body);
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(new SftpPeerFiles(), options);
        SftpVolume? volume = await pair.Client.TryGetVolumeAsync("/srv", Token);
        Assert.Equal(["statvfs@openssh.com /srv"], pair.Asked);
        Assert.Equal(
            new SftpVolume
            {
                TotalBytes = 1_024_000,
                FreeBytes = 512_000,
                AvailableBytes = 409_600,
                TotalFiles = 100,
                AvailableFiles = 50,
                MaxNameLength = 255,
                IsReadOnly = true,
            },
            volume
        );

        // Not by the script any more: one that the server has, and nothing.
        Assert.NotNull(await pair.Client.TryGetVolumeAsync(".", Token));
        Assert.Null(await pair.Client.TryGetVolumeAsync("none", Token));
    }

    // As in OpenSSH's sftp this is the directory that the session starts in, whatever else the server can do.
    [Theory(Timeout = 30_000)]
    [InlineData("~", "RealPath .", "/home/user")]
    [InlineData("~/", "RealPath ./", "/home/user")]
    [InlineData("~/x/~y", "RealPath ./x/~y", "/home/user/x/~y")]
    public async Task The_home_of_the_user_is_where_the_session_starts(string path, string asked, string expected)
    {
        var files = new SftpPeerFiles();
        files.AddFile("/home/user/x/~y", "y"u8);
        foreach (SftpExtensions missing in new[] { SftpExtensions.None, SftpFace.AllExtensions })
        {
            await using SftpPair pair = await SftpPair.OpenAsync(files, SftpFace.Without(missing));
            Assert.Equal(expected, await pair.Client.GetRealPathAsync(path, Token));
            Assert.Equal([asked], pair.Asked);
        }
    }

    // The question that has the whole path goes first, because OpenSSH 9.1 to 9.7 answers the other one with the home of the user
    // who asks, whoever was meant.
    [Theory(Timeout = 30_000)]
    [InlineData(SftpExtensions.None, false, new[] { "expand-path@openssh.com ~anna/x" })]
    [InlineData(SftpExtensions.HomeDirectory, false, new[] { "expand-path@openssh.com ~anna/x" })]
    [InlineData(SftpExtensions.ExpandPath, false, new[] { "home-directory anna", "RealPath /srv/anna/x" })]
    [InlineData(
        SftpExtensions.None,
        true,
        new[] { "expand-path@openssh.com ~anna/x", "home-directory anna", "RealPath /srv/anna/x" }
    )]
    public async Task The_home_of_another_user_is_asked_for_by_name(
        SftpExtensions missing,
        bool isOnlyAnnounced,
        string[] expected
    )
    {
        SftpServerPeerOptions options = SftpFace.Without(
            missing,
            script: request =>
                request switch
                {
                    { Extension: ExpandPath } when isOnlyAnnounced => request.Refuse(SftpError.OperationUnsupported),
                    { Extension: ExpandPath } => request.Names("/mnt/anna/x"),
                    { Extension: HomeDirectory } => request.Names("/srv/anna"),
                    { Type: SftpMessageType.RealPath, Path: "/srv/anna/x" } => request.Names("/mnt/anna/x"),
                    _ => null,
                }
        );
        await using SftpPair pair = await SftpPair.OpenAsync(new SftpPeerFiles(), options);
        Assert.Equal("/mnt/anna/x", await pair.Client.GetRealPathAsync("~anna/x", Token));
        Assert.Equal(expected, pair.Asked);
    }

    // The two extensions have a number each for a user that the server does not know.
    [Theory(Timeout = 30_000)]
    [InlineData(SftpExtensions.None)]
    [InlineData(SftpExtensions.ExpandPath)]
    public async Task A_user_is_known_to_the_server_or_not(SftpExtensions missing)
    {
        await using SftpPair pair = await SftpPair.OpenAsync(new SftpPeerFiles(), SftpFace.Without(missing));
        SftpClient client = pair.Client;
        Assert.Equal("/home/user", await client.TryGetHomeDirectoryAsync(cancellationToken: Token));
        Assert.Equal("/home/user", await client.TryGetHomeDirectoryAsync("user", Token));
        Assert.Null(await client.TryGetHomeDirectoryAsync("nobody-here", Token));
        SftpException unknown = await Assert.ThrowsAsync<SftpException>(() => client.GetRealPathAsync("~nobody-here/x", Token));
        Assert.Equal(SftpError.NoSuchFile, unknown.Reason);
        Assert.Equal("~nobody-here/x", unknown.Path);
    }

    // The answer goes back to the server in front of the rest of the path. An empty one would make the root of that.
    [Fact(Timeout = 30_000)]
    public async Task A_home_that_makes_no_path_is_refused()
    {
        string longest = "/" + new string('a', 4_095);
        string home = longest;
        SftpServerPeerOptions options = SftpFace.Without(
            SftpExtensions.ExpandPath,
            script: request =>
                request.Extension == HomeDirectory ? request.Names(home)
                : request.Path == $"{longest}/x" ? request.Names("/mnt/anna/x")
                : null
        );
        await using SftpPair pair = await SftpPair.OpenAsync(new SftpPeerFiles(), options);
        Assert.Equal("/mnt/anna/x", await pair.Client.GetRealPathAsync("~anna/x", Token));

        string[] homes = ["", "/srv/a\0b", longest + "a"];
        foreach (string unusable in homes)
        {
            home = unusable;
            int before = pair.Asked.Length;
            SftpException refused = await Assert.ThrowsAsync<SftpException>(() => pair.Client.GetRealPathAsync("~anna/x", Token));
            Assert.Equal(SftpError.Failure, refused.Reason);
            Assert.Equal("~anna/x", refused.Path);
            Assert.Equal(before + 1, pair.Asked.Length);
        }

        Assert.Equal("/home/user", await pair.Client.GetRealPathAsync(".", Token));
    }

    // Both kinds share the thousand of a request, and a number goes out once. One without a name is not in the result.
    [Fact(Timeout = 30_000)]
    public async Task Owners_get_their_names_in_lots()
    {
        List<(int Users, int Groups)> lots = [];
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Extension != "users-groups-by-id@openssh.com")
                {
                    return null;
                }

                lots.Add((request.UserIds.Length, request.GroupIds.Length));
                using var users = new WireBuffer();
                using var groups = new WireBuffer();
                using var body = new WireBuffer();
                foreach (uint id in request.UserIds)
                {
                    users.WriteText(NameOf("u", id));
                }

                foreach (uint id in request.GroupIds)
                {
                    groups.WriteText(NameOf("g", id));
                }

                body.WriteString(users.Span);
                body.WriteString(groups.Span);
                return Reply(request, body);
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(new SftpPeerFiles(), options);
        uint[] userIds = [.. Enumerable.Range(0, 2_500).Select(static i => (uint)i), 5, 5, 2_499];
        uint[] groupIds = [.. Enumerable.Range(0, 700).Select(static i => uint.MaxValue - (uint)i), uint.MaxValue];
        SftpOwnerNames? names = await pair.Client.TryGetOwnerNamesAsync(userIds, groupIds.ToHashSet(), Token);
        Assert.NotNull(names);
        Assert.Equal([(1_000, 0), (1_000, 0), (500, 500), (0, 200)], lots.ToArray());
        Assert.Equal(Expected("u", userIds), Sorted(names.Users));
        Assert.Equal(Expected("g", groupIds), Sorted(names.Groups));

        // Nothing to ask for is no reason to ask, and not the null of a server that cannot say.
        SftpOwnerNames? none = await pair.Client.TryGetOwnerNamesAsync([], [], Token);
        Assert.NotNull(none);
        Assert.Empty(none.Users);
        Assert.Empty(none.Groups);
        Assert.Equal(4, lots.Count);

        static string NameOf(string kind, uint id) =>
            id % 7 == 0 ? "" : string.Create(CultureInfo.InvariantCulture, $"{kind}{id}");

        static KeyValuePair<uint, string>[] Expected(string kind, uint[] ids) =>
            [.. ids.Distinct().Where(static id => id % 7 != 0).Order().Select(id => KeyValuePair.Create(id, NameOf(kind, id)))];

        static KeyValuePair<uint, string>[] Sorted(IReadOnlyDictionary<uint, string> found) =>
            [.. found.OrderBy(static pair => pair.Key)];
    }

    // The draft has the link first. OpenSSH read the target first from its beginning, and so do the servers that came after it,
    // but for three, which take over the mistake only for a client that calls itself OpenSSH.
    [Theory(Timeout = 30_000)]
    [InlineData("SSH-2.0-OpenSSH_10.6", true)]
    [InlineData("SSH-2.0-OpenSSH_for_Windows_9.5", true)]
    [InlineData("SSH-2.0-mod_sftp", true)]
    [InlineData("SSH-2.0-APACHE-SSHD-2.12.1", true)]
    [InlineData("SSH-2.0-SFTPGo_2.6.4", true)]
    [InlineData("SSH-2.0-AsyncSSH_2.21.0", false)]
    [InlineData("SSH-2.0-libssh_0.11.1", false)]
    [InlineData("SSH-2.0-ssh2js1.17.0srv", false)]
    public async Task A_link_is_made_in_the_order_that_its_server_reads(string identification, bool isTargetFirst)
    {
        var files = new SftpPeerFiles();
        await using SftpPair pair = await SftpPair.OpenAsync(
            files,
            new SftpServerPeerOptions { Habits = isTargetFirst ? SftpServerHabits.None : SftpServerHabits.DraftSymlinkOrder },
            SftpFace.Settings(identification: identification)
        );
        await pair.Client.CreateSymbolicLinkAsync("link", "target", Token);
        Assert.Equal([isTargetFirst ? "SymLink target link" : "SymLink link target"], pair.Asked);
        Assert.Equal(["/home/user/link"], files.Paths.ToArray());
        Assert.Equal("target", await pair.Client.ReadSymbolicLinkAsync("link", Token));
    }

    // One group of attributes in a request: OpenSSH sets several one after another and reports only the last failure.
    // Expected: struct.pack of the path, the flags of section 5 of the draft and the values.
    [Fact(Timeout = 30_000)]
    public async Task A_setter_sends_what_it_sets_and_nothing_beside_it()
    {
        // 0640, and 04755 with the bit that runs a program as its owner.
        const UnixFileMode Permissions = (UnixFileMode)0x1A0;
        const UnixFileMode SetUser = (UnixFileMode)0x9ED;
        var access = new DateTimeOffset(2025, 6, 7, 8, 9, 10, 999, TimeSpan.Zero);
        var write = new DateTimeOffset(2026, 1, 2, 5, 4, 5, TimeSpan.FromHours(2));
        // The protocol has no room for these.
        var early = new DateTimeOffset(1969, 12, 31, 23, 59, 59, TimeSpan.Zero);
        var late = new DateTimeOffset(2107, 1, 1, 0, 0, 0, TimeSpan.Zero);
        const string Itself = "000000146C73657473746174406F70656E7373682E636F6D";
        (Func<SftpClient, Task> Call, string Body)[] rows =
        [
            (client => client.SetPermissionsAsync("a", Permissions, cancellationToken: Token), "000000016100000004000001A0"),
            (client => client.SetPermissionsAsync("a", SetUser, cancellationToken: Token), "000000016100000004000009ED"),
            (client => client.SetPermissionsAsync("a", Permissions, false, Token), $"{Itself}000000016100000004000001A0"),
            (
                client => client.SetOwnerAsync("a", 5, uint.MaxValue, cancellationToken: Token),
                "00000001610000000200000005FFFFFFFF"
            ),
            (client => client.SetOwnerAsync("a", 5, 6, false, Token), $"{Itself}0000000161000000020000000500000006"),
            (client => client.SetTimesAsync("a", access, write, cancellationToken: Token), "0000000161000000086843F3A6695735A5"),
            (client => client.SetTimesAsync("a", early, late, cancellationToken: Token), "00000001610000000800000000FFFFFFFF"),
            (client => client.SetTimesAsync("a", access, write, false, Token), $"{Itself}0000000161000000086843F3A6695735A5"),
        ];
        List<string> wrong = [];
        foreach ((Func<SftpClient, Task> call, string body) in rows)
        {
            var files = new SftpPeerFiles();
            files.AddFile("/home/user/a", "a"u8);
            await using SftpPair pair = await SftpPair.OpenAsync(files);
            int before = pair.Peer.Requests.Count;
            await call(pair.Client);
            string sent = string.Join(
                ' ',
                pair.Peer.Requests.Skip(before).Select(static request => Convert.ToHexString(request.Body.Span))
            );
            if (sent != body)
            {
                wrong.Add($"{sent} and not {body}");
            }
        }

        Assert.Empty(wrong);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_link_is_followed_or_changed_itself()
    {
        var first = new DateTimeOffset(2025, 6, 7, 8, 9, 10, TimeSpan.Zero);
        DateTimeOffset second = first.AddDays(1);
        var files = new SftpPeerFiles();
        files.AddFile("/home/user/a", "a"u8);
        files.AddLink("/home/user/link", "a");
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        SftpClient client = pair.Client;
        await client.SetTimesAsync("link", first, first, cancellationToken: Token);
        await client.SetTimesAsync("link", second, second, followLinks: false, Token);
        Assert.Equal(first, files.Find("a")?.LastWriteTime);
        Assert.Equal(first, files.Find("a")?.LastAccessTime);
        Assert.Equal(second, files.Find("link")?.LastWriteTime);

        await client.SetPermissionsAsync("link", UnixFileMode.UserRead, cancellationToken: Token);
        Assert.Equal(UnixFileMode.UserRead, files.Find("a")?.Permissions);
        // Linux has no permissions of a link.
        SftpException refused = await Assert.ThrowsAsync<SftpException>(() =>
            client.SetPermissionsAsync("link", UnixFileMode.UserWrite, followLinks: false, Token)
        );
        Assert.Equal(SftpError.Failure, refused.Reason);
        Assert.Equal(UnixFileMode.UserRead, files.Find("a")?.Permissions);

        await client.SetOwnerAsync("link", 5, 6, followLinks: false, Token);
        Assert.Equal(5u, files.Find("link")?.UserId);
        Assert.Equal(6u, files.Find("link")?.GroupId);
        Assert.Equal(SftpPeerFiles.UserId, files.Find("a")?.UserId);
    }

    [Fact(Timeout = 30_000)]
    public async Task Bits_that_are_no_permission_are_refused_before_anything_is_sent()
    {
        const UnixFileMode Directory = (UnixFileMode)0x41ED;
        await using SftpPair pair = await SftpPair.OpenAsync(new SftpPeerFiles());
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            pair.Client.SetPermissionsAsync("a", Directory, cancellationToken: Token)
        );
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => pair.Client.CreateDirectoryAsync("a", Directory, Token));
        Assert.Empty(pair.Asked);
    }

    private static SftpPeerAnswer Reply(SftpPeerRequest request, WireBuffer body) =>
        new(SftpPeerMessages.Message(SftpMessageType.ExtendedReply, request.Id, body.Span));
}
