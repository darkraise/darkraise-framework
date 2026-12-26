using System.Globalization;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sftp;

// What arrives when a tree is downloaded. SftpTreeDownloadProblemTests has what does not, and SftpHostileServerTests what must
// not.
public sealed class SftpTreeDownloadTests : IDisposable
{
    private static readonly DateTimeOffset Time = new(2020, 2, 29, 12, 34, 56, TimeSpan.Zero);

    // The scripted server gives it to everything that has no other time, and so to all directories.
    private static readonly DateTime ServerTime = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private readonly SftpTreeFolderForTests _folder = new();
    private readonly SftpPeerFiles _files = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Dispose();

    [Fact(Timeout = 30_000)]
    public async Task Everything_below_the_directory_goes_into_the_folder_itself()
    {
        _files.AddFile("tree/.hidden", "1"u8);
        _files.AddFile("tree/empty", []);
        _files.AddPattern("tree/large", 600_001);
        _files.AddFile("tree/sub/a b", "22"u8);
        _files.AddFile("tree/sub/deep/caf\u00E9", "333"u8);
        _files.AddDirectory("tree/sub/none");
        await using SftpPair pair = await SftpPair.OpenAsync(_files);

        // Neither this folder nor the one it lies in is there.
        string target = _folder.PathOf("new/folder");
        SftpTreeResult result = await pair.Client.DownloadTreeAsync("tree", target, cancellationToken: Token);

        Assert.Equal(["5 files, 0 unchanged, 4 directories, 600007 bytes, 0 problems"], result.Lines());
        string[] contents = _folder.ContentsOf("new/folder");
        Assert.Equal(8, contents.Length);
        Assert.Equal(_files.ContentsOf("tree"), contents);
    }

    [Theory(Timeout = 30_000)]
    [InlineData("tree")]
    [InlineData("tree/")]
    [InlineData("./tree")]
    [InlineData("/home/user/tree")]
    [InlineData("link")]
    public async Task The_directory_may_be_named_in_any_way(string path)
    {
        _files.AddFiles("tree/sub/a");
        _files.AddLink("link", "tree");
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        SftpTreeResult result = await pair.Client.DownloadTreeAsync(path, _folder.Tree, cancellationToken: Token);
        Assert.Equal(["1 files, 0 unchanged, 2 directories, 1 bytes, 0 problems"], result.Lines());
        Assert.Equal(["tree", "tree/sub", "tree/sub/a"], _folder.Paths);
    }

    // To REALPATH alone, which a tree asks when links are followed, "~" is a home directory.
    [Fact(Timeout = 30_000)]
    public async Task A_directory_whose_name_begins_with_a_tilde_is_no_home()
    {
        _files.AddFiles("~x/sub/a");
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        var options = new SftpTransferOptions { FollowLinks = true };
        SftpTreeResult result = await pair.Client.DownloadTreeAsync("~x", _folder.Tree, options, cancellationToken: Token);
        Assert.Equal(["1 files, 0 unchanged, 2 directories, 1 bytes, 0 problems"], result.Lines());
    }

    [Fact(Timeout = 30_000)]
    public async Task What_the_folder_holds_already_stays_but_for_files_of_the_same_name()
    {
        _files.AddFile("tree/a", "new"u8);
        _files.AddFile("tree/sub/b", "new"u8);
        _folder.Write("tree/a", "an older one"u8);
        _folder.Write("tree/mine", "mine"u8);
        _folder.Write("tree/sub/mine", "mine"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        SftpTreeResult result = await DownloadAsync(pair);
        Assert.Equal(["2 files, 0 unchanged, 2 directories, 6 bytes, 0 problems"], result.Lines());
        Assert.Equal(["tree", "tree/a", "tree/mine", "tree/sub", "tree/sub/b", "tree/sub/mine"], _folder.Paths);
        Assert.Equal("new", _folder.Read("tree/a"));
        Assert.Equal("mine", _folder.Read("tree/mine"));
    }

    // A listing says of each file what a STAT would, and a directory is closed before the first of its files is opened.
    [Fact(Timeout = 30_000)]
    public async Task The_server_is_asked_no_more_than_it_takes()
    {
        _files.AddFiles("tree/a", "tree/b", "tree/sub/c");
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        await DownloadAsync(pair);
        await pair.SettleAsync();

        string[] asked = pair.Asked;
        Assert.Equal(["Stat tree"], pair.AskedFor("Stat", "LStat"));
        Assert.Equal(["OpenDir tree", "OpenDir tree/sub"], pair.AskedFor("OpenDir"));
        Assert.InRange(Array.IndexOf(asked, "Close tree"), 1, Array.IndexOf(asked, "Open tree/a"));
        Assert.InRange(Array.IndexOf(asked, "Close tree/sub"), 1, Array.IndexOf(asked, "Open tree/sub/c"));
    }

    [Fact(Timeout = 30_000)]
    public async Task What_is_listed_without_a_type_is_asked_for()
    {
        _files.AddFiles("tree/a", "tree/sub/b");
        _files.AddLink("tree/link", "a");
        var names = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["tree"] = ["a", "link", "sub"],
            ["tree/sub"] = ["b"],
        };
        var options = new SftpServerPeerOptions
        {
            // The bare names, once for each directory.
            Script = request =>
                request.Type != SftpMessageType.ReadDir ? null
                : names.Remove(request.Path!, out string[]? listed) ? request.Names(listed)
                : request.Refuse(SftpError.EndOfFile),
        };
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options);
        SftpTreeResult result = await DownloadAsync(pair);
        Assert.Equal(["2 files, 0 unchanged, 2 directories, 2 bytes, 1 problems", "LinkSkipped tree/link"], result.Lines());
        Assert.Equal(["LStat tree/a", "LStat tree/link", "LStat tree/sub", "LStat tree/sub/b"], pair.AskedFor("LStat"));
    }

    // Such a server says of nothing what it is, so a try has to show what is a directory. A link is what it leads to then, for
    // nobody can tell, and it may lead back.
    [Fact(Timeout = 30_000)]
    public async Task A_server_that_never_says_what_a_name_is_gives_its_tree_as_well()
    {
        _files.AddFiles("tree/a", "tree/sub/b");
        _files.AddLink("tree/sub/back", "..");
        _files.AddLink("tree/again", "sub");
        await using SftpPair pair = await SftpPair.OpenAsync(
            _files,
            new SftpServerPeerOptions { Habits = SftpServerHabits.NoPermissions }
        );
        SftpTreeResult result = await DownloadAsync(pair);
        Assert.Equal(
            ["3 files, 0 unchanged, 3 directories, 3 bytes, 2 problems", "LinkLoop tree/again/back", "LinkLoop tree/sub/back"],
            result.Lines()
        );
        Assert.Equal(["tree", "tree/a", "tree/again", "tree/again/b", "tree/sub", "tree/sub/b"], _folder.Paths);
        await pair.SettleAsync();
    }

    // An archive that was unpacked twice, which a server without types lists twice in the same words. It refuses to read what is no
    // link with the code of OpenSSH, or with the one for anything else.
    [Theory(Timeout = 30_000)]
    [InlineData(SftpError.BadMessage)]
    [InlineData(SftpError.Failure)]
    public async Task A_directory_in_another_of_the_same_name_is_no_link_back(SftpError noLink)
    {
        _files.AddFiles("tree/a/a/f");
        var options = new SftpServerPeerOptions
        {
            Habits = SftpServerHabits.NoPermissions,
            Script = request => request.Type == SftpMessageType.ReadLink ? request.Refuse(noLink) : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options);
        SftpTreeResult result = await DownloadAsync(pair);
        Assert.Equal(["1 files, 0 unchanged, 3 directories, 1 bytes, 0 problems"], result.Lines());
        Assert.Equal(["tree", "tree/a", "tree/a/a", "tree/a/a/f"], _folder.Paths);
    }

    // The link itself leads out of the tree, and the real directory in it leads back. The log grows whenever anything is listed, so
    // that only the path tells.
    [Fact(Timeout = 30_000)]
    public async Task A_directory_below_a_link_is_known_again_where_no_type_is_sent()
    {
        _files.AddFiles("tree/log");
        _files.AddLink("tree/up", "..");
        int listed = 0;
        var options = new SftpServerPeerOptions
        {
            Habits = SftpServerHabits.NoPermissions,
            Script = request =>
            {
                if (request.Type == SftpMessageType.OpenDir)
                {
                    _files.AddFile("tree/log", new byte[++listed]);
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options);
        SftpTreeResult result = await DownloadAsync(pair);
        Assert.Equal((1, 2), (result.FileCount, result.DirectoryCount));
        Assert.Equal(
            ["LinkLoop tree/up/tree"],
            result.Lines()[1..].Where(static line => !line.StartsWith("SourceChanged ", StringComparison.Ordinal))
        );
        Assert.Equal(["tree", "tree/log", "tree/up"], _folder.Paths);
    }

    // Whatever a server does otherwise, says or cannot do: it may clean a path where it should resolve it, and may read no link, or
    // not for this user.
    [Fact(Timeout = 30_000)]
    public async Task A_link_back_is_no_way_round_on_any_kind_of_server()
    {
        _files.AddFiles("tree/a", "tree/sub/b");
        _files.AddLink("tree/sub/back", "..");
        _files.AddLink("tree/sub/here", ".");
        const string Expected = "2 files, 2 directories, 2 problems: tree tree/a tree/sub tree/sub/b";
        const SftpServerHabits Untyped = SftpServerHabits.NoPermissions;
        SftpServerHabits[] habitsAlone = Enum.GetValues<SftpServerHabits>();
        SftpError[] refusals = [SftpError.OperationUnsupported, SftpError.PermissionDenied, SftpError.NoSuchFile];
        (SftpServerHabits Habits, SftpError? Refusal)[] servers =
        [
            .. habitsAlone.Select(static habit => (habit, (SftpError?)null)),
            .. habitsAlone.Select(static habit => (habit | Untyped, (SftpError?)null)),
            .. refusals.Select(static refusal => (Untyped, (SftpError?)refusal)),
        ];
        var wrong = new List<string>();
        foreach ((SftpServerHabits habits, SftpError? refusal) in servers)
        {
            foreach (bool resolves in new[] { true, false })
            {
                var options = new SftpServerPeerOptions { Habits = habits, Script = Script(resolves, refusal) };
                await using SftpPair pair = await SftpPair.OpenAsync(_files, options);
                SftpTreeResult result = await DownloadAsync(pair, new SftpTransferOptions { FollowLinks = true });
                string done = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{result.FileCount} files, {result.DirectoryCount} directories, {result.ProblemCount} problems"
                );
                string row = $"{done}: {string.Join(' ', _folder.Paths)}";
                if (row != Expected)
                {
                    wrong.Add($"{habits}, resolves {resolves}, READLINK {refusal}: {row}");
                }
            }
        }

        Assert.Empty(wrong);

        static Func<SftpPeerRequest, SftpPeerAnswer?> Script(bool resolves, SftpError? refusal) =>
            request =>
                request.Type switch
                {
                    SftpMessageType.RealPath when !resolves => request.Names($"{SftpPeerFiles.Home}/{request.Path}"),
                    SftpMessageType.ReadLink when refusal is { } code => request.Refuse(code),
                    _ => null,
                };
    }

    [Fact(Timeout = 30_000)]
    public async Task A_link_that_is_followed_counts_as_what_it_leads_to()
    {
        _files.AddFiles("outside/a", "outside/sub/b");
        _files.AddLink("tree/file", "../outside/a");
        _files.AddLink("tree/folder", "../outside");
        _files.AddLink("tree/nowhere", "none");
        _files.AddLink("tree/self", "self");
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        SftpTreeResult result = await DownloadAsync(pair, new SftpTransferOptions { FollowLinks = true });
        Assert.Equal(
            [
                "3 files, 0 unchanged, 3 directories, 3 bytes, 2 problems",
                "Failed tree/nowhere (NoSuchFile)",
                "Failed tree/self (NoSuchFile)",
            ],
            result.Lines()
        );
        Assert.Equal(["file 1", "folder/", "folder/a 1", "folder/sub/", "folder/sub/b 1"], LengthsBelow("tree"));
        Assert.Null(new FileInfo(_folder.PathOf("tree/file")).LinkTarget);
    }

    // The first one leads to where the tree lies, so the tree itself comes up again below it.
    [Theory(Timeout = 30_000)]
    [InlineData("tree/up", "..", "tree/up/tree", 3)]
    [InlineData("tree/here", ".", "tree/here", 2)]
    [InlineData("tree/sub/root", "..", "tree/sub/root", 2)]
    [InlineData("tree/sub/far", "/home/user/tree", "tree/sub/far", 2)]
    [InlineData("tree/sub/self", "../sub", "tree/sub/self", 2)]
    public async Task A_link_is_not_followed_back_into_a_directory_it_lies_in(
        string link,
        string target,
        string loop,
        int directories
    )
    {
        _files.AddFiles("tree/sub/a");
        _files.AddLink(link, target);
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        SftpTreeResult result = await DownloadAsync(pair, new SftpTransferOptions { FollowLinks = true });
        string done = string.Create(
            CultureInfo.InvariantCulture,
            $"1 files, 0 unchanged, {directories} directories, 1 bytes, 1 problems"
        );
        Assert.Equal([done, $"LinkLoop {loop}"], result.Lines());
        Assert.DoesNotContain(loop, _folder.Paths);
    }

    [Fact(Timeout = 30_000)]
    public async Task Two_directories_that_link_to_each_other_come_to_an_end()
    {
        _files.AddFiles("tree/a/x", "tree/b/y");
        _files.AddLink("tree/a/b", "../b");
        _files.AddLink("tree/b/a", "../a");
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        SftpTreeResult result = await DownloadAsync(pair, new SftpTransferOptions { FollowLinks = true });
        Assert.Equal(
            ["4 files, 0 unchanged, 5 directories, 4 bytes, 2 problems", "LinkLoop tree/a/b/a", "LinkLoop tree/b/a/b"],
            result.Lines()
        );
    }

    // A link has permissions and a time of its own, and what is preserved is meant for the folder.
    [Fact(Timeout = 30_000)]
    public async Task The_local_folder_itself_may_be_a_link()
    {
        _files.AddDirectory("tree", Mode("751"));
        _files.AddFiles("tree/a", "tree/sub/b");
        Directory.CreateDirectory(_folder.PathOf("real"));
        _folder.AddLink("tree", "real", toFolder: true);
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        var options = new SftpTransferOptions { PreserveTimes = true, PreservePermissions = true };
        SftpTreeResult result = await DownloadAsync(pair, options);
        Assert.Equal(["2 files, 0 unchanged, 2 directories, 2 bytes, 0 problems"], result.Lines());
        Assert.Equal(["real", "real/a", "real/sub", "real/sub/b", "tree"], _folder.Paths);
        Assert.Equal(ServerTime, Directory.GetLastWriteTimeUtc(_folder.PathOf("real")));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(Mode("751"), _folder.BitsOf("real"));
        }
    }

    // Each file gives its folder a new time, so a folder gets its own one when the last of them is there.
    [Fact(Timeout = 30_000)]
    public async Task Preserved_times_are_those_of_the_files_and_of_every_folder()
    {
        _files.AddFile("tree/a", "1"u8, time: Time);
        for (int i = 0; i < 20; i++)
        {
            _files.AddFile(string.Create(CultureInfo.InvariantCulture, $"tree/new/{i}"), "1"u8, time: Time);
        }

        _files.AddFile("tree/old/b", "1"u8, time: Time);
        Directory.CreateDirectory(_folder.PathOf("tree/old"));
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        await DownloadAsync(pair);
        Assert.NotEqual(Time.UtcDateTime, File.GetLastWriteTimeUtc(_folder.PathOf("tree/a")));
        Assert.NotEqual(ServerTime, Directory.GetLastWriteTimeUtc(_folder.PathOf("tree/new")));

        SftpTreeResult result = await DownloadAsync(pair, new SftpTransferOptions { PreserveTimes = true });

        Assert.Equal(["22 files, 0 unchanged, 3 directories, 22 bytes, 0 problems"], result.Lines());
        Assert.All(
            ["tree/a", "tree/new/0", "tree/new/19", "tree/old/b"],
            path => Assert.Equal(Time.UtcDateTime, File.GetLastWriteTimeUtc(_folder.PathOf(path)))
        );
        Assert.All(
            ["tree", "tree/new", "tree/old"],
            path => Assert.Equal(ServerTime, Directory.GetLastWriteTimeUtc(_folder.PathOf(path)))
        );
    }

    // A time of 0 is that of a server which knows none, so it says nothing about the content.
    [Fact(Timeout = 30_000)]
    public async Task Files_that_are_there_with_their_length_and_time_are_passed_over()
    {
        foreach (string path in new[] { "tree/same", "tree/longer", "tree/later", "tree/sub/same" })
        {
            _files.AddFile(path, "1"u8, time: Time);
        }

        _files.AddFile("tree/timeless", "1"u8, time: DateTimeOffset.UnixEpoch);
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        var options = new SftpTransferOptions { Resume = true, PreserveTimes = true };
        SftpTreeResult first = await DownloadAsync(pair, options);
        Assert.Equal(["5 files, 0 unchanged, 2 directories, 5 bytes, 0 problems"], first.Lines());

        _files.AddFile("tree/longer", "22"u8, time: Time);
        _files.AddFile("tree/later", "3"u8, time: Time.AddSeconds(1));
        SftpTreeResult second = await DownloadAsync(pair, options);
        Assert.Equal(["3 files, 2 unchanged, 2 directories, 4 bytes, 0 problems"], second.Lines());
        Assert.Equal("22", _folder.Read("tree/longer"));
        Assert.Equal("3", _folder.Read("tree/later"));
        Assert.Single(pair.Asked, static request => request == "Open tree/same");

        // Without the times nothing tells a file that is whole from another one of its length.
        SftpTreeResult third = await DownloadAsync(pair, new SftpTransferOptions { Resume = true });
        Assert.Equal(["5 files, 0 unchanged, 2 directories, 6 bytes, 0 problems"], third.Lines());
    }

    // No READ behind the first two million bytes gets an answer, so the first call cannot come to the end, and it is cancelled
    // when it has a MiB of the large file.
    [Fact(Timeout = 30_000)]
    public async Task A_tree_that_was_cut_off_goes_on_where_it_was()
    {
        const int Length = 3_000_000;
        _files.AddFile("tree/a", "1"u8, time: Time);
        _files.AddPattern("tree/large", Length);
        var options = new SftpTransferOptions
        {
            Resume = true,
            PreserveTimes = true,
            MaxConcurrentFiles = 1,
        };
        var held = new SftpServerPeerOptions
        {
            Script = static request =>
                request is { Type: SftpMessageType.Read, Path: "tree/large", Offset: >= 2_000_000 } ? new SftpPeerAnswer() : null,
        };
        using var cut = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var clock = new ManualClock();
        await using (SftpPair pair = await SftpPair.OpenAsync(_files, held, SftpFace.Settings() with { Time = clock }))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                pair.Client.DownloadTreeAsync("tree", _folder.Tree, options, new CutProgress(clock, cut), cut.Token)
            );
        }

        string partial = Assert.Single(_folder.Partials);
        long kept = new FileInfo(_folder.PathOf(partial)).Length;
        Assert.InRange(kept, 1024 * 1024, Length - 1);

        await using SftpPair again = await SftpPair.OpenAsync(_files);
        SftpTreeResult result = await DownloadAsync(again, options);
        string done = string.Create(
            CultureInfo.InvariantCulture,
            $"1 files, 1 unchanged, 1 directories, {Length - kept} bytes, 0 problems"
        );
        Assert.Equal([done], result.Lines());
        Assert.Equal(_files.ContentsOf("tree"), _folder.ContentsOf("tree"));
    }

    // A folder is made with what its files need, so one that nobody may write to gets its files too.
    [Fact(Timeout = 30_000)]
    public async Task New_folders_and_files_get_the_permissions_of_their_sources_less_the_umask()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no file modes.");
        AddWithModes("tree/shared", "777", "tree/shared/a", "666");
        AddWithModes("tree/closed", "555", "tree/closed/b", "444");
        AddWithModes("tree/private", "700", "tree/private/c", "600");
        AddWithModes("tree/mine", "755", "tree/mine/d", "644");
        Directory.CreateDirectory(_folder.PathOf("tree/mine"));
        _folder.SetBits("tree/mine", Mode("700"));
        Directory.CreateDirectory(_folder.PathOf("reference"));
        UnixFileMode granted = _folder.BitsOf("reference");
        await using SftpPair pair = await SftpPair.OpenAsync(_files);

        SftpTreeResult result = await DownloadAsync(pair);

        Assert.Equal(["4 files, 0 unchanged, 5 directories, 4 bytes, 0 problems"], result.Lines());
        Assert.Equal(Mode("777") & granted, _folder.BitsOf("tree/shared"));
        Assert.Equal(Mode("666") & granted, _folder.BitsOf("tree/shared/a"));
        Assert.Equal(Mode("555") & granted, _folder.BitsOf("tree/closed"));
        Assert.Equal(Mode("444") & granted, _folder.BitsOf("tree/closed/b"));
        Assert.Equal(Mode("700") & granted, _folder.BitsOf("tree/private"));
        Assert.Equal(Mode("600") & granted, _folder.BitsOf("tree/private/c"));

        // It was there, and nobody has asked to open it to others.
        Assert.Equal(Mode("700"), _folder.BitsOf("tree/mine"));
        Assert.Equal(Mode("644") & granted, _folder.BitsOf("tree/mine/d"));
    }

    // The bits that give a program its owner's rights stay behind.
    [Fact(Timeout = 30_000)]
    public async Task Preserved_permissions_are_exact_for_folders_that_were_there_too()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no file modes.");
        AddWithModes("tree/shared", "2777", "tree/shared/a", "4777");
        AddWithModes("tree/closed", "555", "tree/closed/b", "400");
        AddWithModes("tree/mine", "751", "tree/mine/c", "640");
        Directory.CreateDirectory(_folder.PathOf("tree/mine"));
        _folder.SetBits("tree/mine", Mode("700"));
        await using SftpPair pair = await SftpPair.OpenAsync(_files);

        SftpTreeResult result = await DownloadAsync(pair, new SftpTransferOptions { PreservePermissions = true });

        Assert.Equal(["3 files, 0 unchanged, 4 directories, 3 bytes, 0 problems"], result.Lines());
        Assert.Equal(Mode("777"), new DirectoryInfo(_folder.PathOf("tree/shared")).UnixFileMode);
        Assert.Equal(Mode("777"), new FileInfo(_folder.PathOf("tree/shared/a")).UnixFileMode);
        Assert.Equal(Mode("555"), _folder.BitsOf("tree/closed"));
        Assert.Equal(Mode("400"), _folder.BitsOf("tree/closed/b"));
        Assert.Equal(Mode("751"), _folder.BitsOf("tree/mine"));
        Assert.Equal(Mode("640"), _folder.BitsOf("tree/mine/c"));
    }

    // None of the twelve files gets its bytes before three of them are open, and a fourth is not opened while those are.
    [Fact(Timeout = 30_000)]
    public async Task As_many_files_move_at_a_time_as_the_options_say()
    {
        for (int i = 0; i < 12; i++)
        {
            _files.AddFiles(string.Create(CultureInfo.InvariantCulture, $"tree/{i}"));
        }

        var enough = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int open = 0;
        int most = 0;
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                switch (request.Type)
                {
                    case SftpMessageType.Open:
                        open++;
                        most = Math.Max(most, open);
                        if (open == 3)
                        {
                            enough.TrySetResult();
                        }

                        return null;
                    case SftpMessageType.Read:
                        return new SftpPeerAnswer(request.Serve()) { After = enough.Task };
                    case SftpMessageType.Close when request.Path != "tree":
                        open--;
                        return null;
                    default:
                        return null;
                }
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options);
        SftpTreeResult result = await DownloadAsync(pair, new SftpTransferOptions { MaxConcurrentFiles = 3 });
        Assert.Equal(["12 files, 0 unchanged, 1 directories, 12 bytes, 0 problems"], result.Lines());
        Assert.Equal(3, most);
    }

    [Fact(Timeout = 30_000)]
    public async Task Progress_tells_the_end_of_each_file_and_adds_them_up()
    {
        _files.AddPattern("tree/a", 100_000);
        _files.AddFile("tree/sub/b", "22"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        var progress = new SftpTreeProgress();
        await pair.Client.DownloadTreeAsync("tree", _folder.Tree, progress: progress, cancellationToken: Token);

        List<SftpProgress> reports = progress.Reports;
        Assert.Contains(reports, static report => report is { Path: "tree/a", FileBytes: 100_000, FileLength: 100_000 });
        Assert.Contains(reports, static report => report is { Path: "tree/sub/b", FileBytes: 2, FileLength: 2 });
        Assert.Equal((2, 100_002L), (reports[^1].FilesCompleted, reports[^1].BytesTransferred));
    }

    private static UnixFileMode Mode(string octal) => SftpTreeFace.Mode(octal);

    private Task<SftpTreeResult> DownloadAsync(SftpPair pair, SftpTransferOptions? options = null) =>
        pair.Client.DownloadTreeAsync("tree", _folder.Tree, options, cancellationToken: Token);

    // Each line without the hash.
    private string[] LengthsBelow(string folder) =>
        [.. _folder.ContentsOf(folder).Select(static line => string.Join(' ', line.Split(' ')[..^1].DefaultIfEmpty(line)))];

    private void AddWithModes(string directory, string directoryMode, string file, string fileMode)
    {
        _files.AddFile(file, "1"u8, Mode(fileMode));
        _files.AddDirectory(directory, Mode(directoryMode));
    }

    // Moves the clock on to the next report, so that there is one for every piece, and cuts the transfer behind the first MiB.
    private sealed class CutProgress(ManualClock clock, CancellationTokenSource cut) : IProgress<SftpProgress>
    {
        public void Report(SftpProgress value)
        {
            clock.Advance(TimeSpan.FromMilliseconds(100));
            if (value.FileBytes >= 1024 * 1024)
            {
                cut.Cancel();
            }
        }
    }
}
