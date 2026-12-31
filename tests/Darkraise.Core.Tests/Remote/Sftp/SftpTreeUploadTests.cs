using System.Globalization;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sftp;

// What arrives when a tree is uploaded. SftpTreeUploadProblemTests has what does not.
public sealed class SftpTreeUploadTests : IDisposable
{
    private static readonly DateTime Time = new(2020, 2, 29, 12, 34, 56, DateTimeKind.Utc);

    private readonly SftpTreeFolderForTests _folder = new();
    private readonly SftpPeerFiles _files = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Dispose();

    [Fact(Timeout = 30_000)]
    public async Task Everything_below_the_folder_goes_into_the_directory_itself()
    {
        byte[] large = new byte[600_001];
        SftpPeerFiles.FillPattern(0, large);
        _folder.Write("tree/.hidden", "1"u8);
        _folder.Write("tree/empty", []);
        _folder.Write("tree/large", large);
        _folder.Write("tree/sub/a b", "22"u8);
        _folder.Write("tree/sub/deep/caf\u00E9", "333"u8);
        _folder.Write("tree/system", "1"u8);
        Directory.CreateDirectory(_folder.PathOf("tree/sub/none"));
        Hide("tree/system");
        Hide("tree/sub");
        await using SftpPair pair = await SftpPair.OpenAsync(_files);

        SftpTreeResult result = await UploadAsync(pair);

        Assert.Equal(["6 files, 0 unchanged, 4 directories, 600008 bytes, 0 problems"], result.Lines(_folder));
        string[] contents = _files.ContentsOf("up");
        Assert.Equal(9, contents.Length);
        Assert.Equal(_folder.ContentsOf("tree"), contents);
    }

    [Theory(Timeout = 30_000)]
    [InlineData("up")]
    [InlineData("up/")]
    [InlineData("./up")]
    [InlineData("/home/user/up")]
    public async Task The_directory_may_be_named_in_any_way(string path)
    {
        _folder.Write("tree/sub/a", "1"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        SftpTreeResult result = await pair.Client.UploadTreeAsync(_folder.Tree, path, cancellationToken: Token);
        Assert.Equal(["1 files, 0 unchanged, 2 directories, 1 bytes, 0 problems"], result.Lines(_folder));
        Assert.Equal(_folder.ContentsOf("tree"), _files.ContentsOf("up"));
    }

    [Fact(Timeout = 30_000)]
    public async Task What_the_directory_holds_already_stays_but_for_files_of_the_same_name()
    {
        _folder.Write("tree/a", "new"u8);
        _folder.Write("tree/sub/b", "new"u8);
        _files.AddFile("up/a", "an older one"u8);
        _files.AddFile("up/theirs", "theirs"u8);
        _files.AddFile("up/sub/theirs", "theirs"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        SftpTreeResult result = await UploadAsync(pair);
        Assert.Equal(["2 files, 0 unchanged, 2 directories, 6 bytes, 0 problems"], result.Lines(_folder));
        Assert.Equal(5, _files.ContentsOf("up").Length);
        Assert.Equal("new"u8, _files.Read("up/a"));
        Assert.Equal("new"u8, _files.Read("up/sub/b"));
        Assert.Equal("theirs"u8, _files.Read("up/theirs"));
        Assert.Equal("theirs"u8, _files.Read("up/sub/theirs"));
    }

    // Nothing can have the name of a file in a directory that this call has made.
    [Fact(Timeout = 30_000)]
    public async Task In_a_new_directory_nobody_asks_for_the_place_of_a_file()
    {
        _folder.Write("tree/a", "1"u8);
        _folder.Write("tree/sub/b", "1"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        await UploadAsync(pair);
        Assert.Equal(["MkDir up", "MkDir up/sub"], pair.AskedFor("MkDir"));
        string[] asked = pair.AskedFor("LStat", "Stat");
        Assert.DoesNotContain("LStat up/a", asked);
        Assert.DoesNotContain("LStat up/sub/b", asked);

        await UploadAsync(pair);
        asked = pair.AskedFor("LStat", "Stat");
        Assert.Contains("LStat up/a", asked);
        Assert.Contains("LStat up/sub/b", asked);
    }

    // They are the server's own, and whoever has put them there wants to be served by them.
    [Fact(Timeout = 30_000)]
    public async Task Remote_links_to_directories_are_gone_into()
    {
        _folder.Write("tree/a", "1"u8);
        _folder.Write("tree/sub/b", "2"u8);
        _files.AddDirectory("elsewhere");
        _files.AddLink("real/sub", "../elsewhere");
        _files.AddLink("up", "real");
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        SftpTreeResult result = await UploadAsync(pair);
        Assert.Equal(["2 files, 0 unchanged, 2 directories, 2 bytes, 0 problems"], result.Lines(_folder));
        Assert.Equal("1"u8, _files.Read("real/a"));
        Assert.Equal("2"u8, _files.Read("elsewhere/b"));
        Assert.Equal(SftpFileType.SymbolicLink, _files.Find("up")?.Type);
        Assert.Equal(SftpFileType.SymbolicLink, _files.Find("real/sub")?.Type);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_link_that_is_followed_counts_as_what_it_leads_to()
    {
        _folder.Write("outside/a", "1"u8);
        _folder.Write("outside/sub/b", "1"u8);
        _folder.AddLink("tree/file", "../outside/a", toFolder: false);
        _folder.AddLink("tree/folder", "../outside", toFolder: true);
        _folder.AddLink("tree/nowhere", "none", toFolder: false);
        _folder.AddLink("tree/self", "self", toFolder: false);
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        SftpTreeResult result = await UploadAsync(pair, new SftpTransferOptions { FollowLinks = true });
        Assert.Equal(
            [
                "3 files, 0 unchanged, 3 directories, 3 bytes, 2 problems",
                "Failed tree/nowhere (FileNotFoundException)",
                "Failed tree/self (IOException)",
            ],
            result.Lines(_folder)
        );
        Assert.Equal(SftpFileType.File, _files.Find("up/file")?.Type);
        Assert.Equal(_folder.ContentsOf("outside"), _files.ContentsOf("up/folder"));
    }

    // The first one leads to where the tree lies, so the tree itself comes up again below it. Null stands for the whole path of
    // the tree.
    [Theory(Timeout = 30_000)]
    [InlineData("tree/up", "..", "tree/up/tree", 3)]
    [InlineData("tree/here", ".", "tree/here", 2)]
    [InlineData("tree/sub/root", "..", "tree/sub/root", 2)]
    [InlineData("tree/sub/far", null, "tree/sub/far", 2)]
    [InlineData("tree/sub/self", "../sub", "tree/sub/self", 2)]
    public async Task A_link_is_not_followed_back_into_a_folder_it_lies_in(
        string link,
        string? target,
        string loop,
        int directories
    )
    {
        _folder.Write("tree/sub/a", "1"u8);
        _folder.AddLink(link, target ?? _folder.Tree, toFolder: true);
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        SftpTreeResult result = await UploadAsync(pair, new SftpTransferOptions { FollowLinks = true });
        string done = string.Create(
            CultureInfo.InvariantCulture,
            $"1 files, 0 unchanged, {directories} directories, 1 bytes, 1 problems"
        );
        Assert.Equal([done, $"LinkLoop {loop}"], result.Lines(_folder));
    }

    // A link has a time of its own, which says nothing about the folder.
    [Fact(Timeout = 30_000)]
    public async Task The_local_folder_itself_may_be_a_link()
    {
        _folder.Write("real/a", "1"u8);
        Directory.SetLastWriteTimeUtc(_folder.PathOf("real"), Time);
        _folder.AddLink("tree", "real", toFolder: true);
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        SftpTreeResult result = await UploadAsync(pair, new SftpTransferOptions { PreserveTimes = true });
        Assert.Equal(["1 files, 0 unchanged, 1 directories, 1 bytes, 0 problems"], result.Lines(_folder));
        Assert.Equal("1"u8, _files.Read("up/a"));
        Assert.Equal(Time, TimeOf("up"));
    }

    // Windows lists such a file with the length that it had when it was closed last, and this one never was.
    [Fact(Timeout = 30_000)]
    public async Task A_file_that_is_still_being_written_arrives_as_far_as_it_is()
    {
        _folder.Write("tree/a", "1"u8);
        await using var log = new FileStream(_folder.PathOf("tree/log"), FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        await log.WriteAsync("so far"u8.ToArray(), Token);
        await log.FlushAsync(Token);
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        SftpTreeResult result = await UploadAsync(pair);
        Assert.Equal(["2 files, 0 unchanged, 1 directories, 7 bytes, 0 problems"], result.Lines(_folder));
        Assert.Equal("so far"u8, _files.Read("up/log"));
    }

    // Where lsetstat is there it is taken, because no link that somebody puts in the directory's place can lead it elsewhere.
    // OpenSSH has it and refuses it all the same where its C library can set nothing without following links. The root is the
    // caller's own path, which may be a link.
    [Theory(Timeout = 30_000)]
    [InlineData(SftpExtensions.None, false, "lsetstat@openssh.com up/sub")]
    [InlineData(SftpExtensions.None, true, "SetStat up/sub")]
    [InlineData(SftpExtensions.LSetStat, false, "SetStat up/sub")]
    public async Task Preserved_times_are_those_of_the_files_and_of_every_directory(
        SftpExtensions missing,
        bool isRefused,
        string expected
    )
    {
        for (int i = 0; i < 20; i++)
        {
            WriteAt(string.Create(CultureInfo.InvariantCulture, $"tree/sub/{i}"), "1"u8, Time.AddSeconds(i));
        }

        Directory.SetLastWriteTimeUtc(_folder.PathOf("tree/sub"), Time.AddDays(1));
        Directory.SetLastWriteTimeUtc(_folder.Tree, Time.AddDays(2));
        SftpServerPeerOptions options = SftpFace.Without(
            missing,
            script: request => isRefused && request.Extension == "lsetstat@openssh.com" ? request.Refuse(SftpError.Failure) : null
        );
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options);
        SftpTreeResult result = await UploadAsync(pair, new SftpTransferOptions { PreserveTimes = true });
        Assert.Equal(["20 files, 0 unchanged, 2 directories, 20 bytes, 0 problems"], result.Lines(_folder));
        Assert.Equal(Time, TimeOf("up/sub/0"));
        Assert.Equal(Time.AddSeconds(19), TimeOf("up/sub/19"));
        Assert.Equal(Time.AddDays(1), TimeOf("up/sub"));
        Assert.Equal(Time.AddDays(2), TimeOf("up"));
        Assert.Contains(expected, pair.Asked);
        Assert.Contains("SetStat up", pair.Asked);
    }

    // A time of 0 is that of a system which knows none, so it says nothing about the content.
    [Fact(Timeout = 30_000)]
    public async Task Files_that_are_there_with_their_length_and_time_are_passed_over()
    {
        foreach (string path in new[] { "tree/same", "tree/longer", "tree/later", "tree/sub/same" })
        {
            WriteAt(path, "1"u8, Time);
        }

        WriteAt("tree/timeless", "1"u8, DateTime.UnixEpoch);
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        var options = new SftpTransferOptions { Resume = true, PreserveTimes = true };
        SftpTreeResult first = await UploadAsync(pair, options);
        Assert.Equal(["5 files, 0 unchanged, 2 directories, 5 bytes, 0 problems"], first.Lines(_folder));

        WriteAt("tree/longer", "22"u8, Time);
        WriteAt("tree/later", "3"u8, Time.AddSeconds(1));
        SftpTreeResult second = await UploadAsync(pair, options);
        Assert.Equal(["3 files, 2 unchanged, 2 directories, 4 bytes, 0 problems"], second.Lines(_folder));
        Assert.Equal("22"u8, _files.Read("up/longer"));
        Assert.Equal("3"u8, _files.Read("up/later"));

        // Without the times nothing tells a file that is whole from another one of its length.
        SftpTreeResult third = await UploadAsync(pair, new SftpTransferOptions { Resume = true });
        Assert.Equal(["5 files, 0 unchanged, 2 directories, 6 bytes, 0 problems"], third.Lines(_folder));
    }

    // An upload goes on 4 MiB before the end of what the first call has left. That call is cancelled when the server has the most
    // of the file, and from there on no WRITE gets an answer, so it cannot come to its end before. The small file lies above the
    // other one and moves alone, so it has arrived by then.
    [Fact(Timeout = 30_000)]
    public async Task A_tree_that_was_cut_off_goes_on_where_it_was()
    {
        const int Length = 6_000_000;
        byte[] large = new byte[Length];
        SftpPeerFiles.FillPattern(0, large);
        WriteAt("tree/a", "1"u8, Time);
        WriteAt("tree/sub/large", large, Time);
        var options = new SftpTransferOptions
        {
            Resume = true,
            PreserveTimes = true,
            MaxConcurrentFiles = 1,
        };
        using var cut = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var cutting = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request is not { Type: SftpMessageType.Write, Offset: >= 5_500_000 })
                {
                    return null;
                }

                // Its callbacks run elsewhere, and not inside the server.
                _ = cut.CancelAsync();
                return new SftpPeerAnswer();
            },
        };
        await using (SftpPair pair = await SftpPair.OpenAsync(_files, cutting))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                pair.Client.UploadTreeAsync(_folder.Tree, "up", options, cancellationToken: cut.Token)
            );
        }

        Assert.Single(_files.Paths, static path => path.EndsWith(".part", StringComparison.Ordinal));

        await using SftpPair again = await SftpPair.OpenAsync(_files);
        SftpTreeResult result = await UploadAsync(again, options);
        Assert.Equal((1, 1), (result.FileCount, result.UnchangedFileCount));
        Assert.Empty(result.Problems);
        Assert.InRange(result.BytesTransferred, 1, Length - 1);
        Assert.Equal(_folder.ContentsOf("tree"), _files.ContentsOf("up"));
    }

    // A directory is made with what its files need, so one that nobody may write to gets its files too.
    [Fact(Timeout = 30_000)]
    public async Task New_directories_and_files_get_the_permissions_of_their_sources_less_the_umask()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no file modes.");
        WriteWithModes("tree/shared", "777", "tree/shared/a", "666");
        WriteWithModes("tree/closed", "555", "tree/closed/b", "444");
        WriteWithModes("tree/private", "700", "tree/private/c", "600");
        WriteWithModes("tree/theirs", "755", "tree/theirs/d", "644");
        _files.AddDirectory("up/theirs", Mode("700"));
        await using SftpPair pair = await SftpPair.OpenAsync(_files, new SftpServerPeerOptions { Umask = Mode("027") });

        SftpTreeResult result = await UploadAsync(pair);

        Assert.Equal(["4 files, 0 unchanged, 5 directories, 4 bytes, 0 problems"], result.Lines(_folder));
        Assert.Equal(Mode("750"), BitsOf("up/shared"));
        Assert.Equal(Mode("640"), BitsOf("up/shared/a"));
        Assert.Equal(Mode("550"), BitsOf("up/closed"));
        Assert.Equal(Mode("440"), BitsOf("up/closed/b"));
        Assert.Equal(Mode("700"), BitsOf("up/private"));
        Assert.Equal(Mode("600"), BitsOf("up/private/c"));

        // It was there, and nobody has asked to open it to others.
        Assert.Equal(Mode("700"), BitsOf("up/theirs"));
        Assert.Equal(Mode("640"), BitsOf("up/theirs/d"));
    }

    // The bits beside them, here the one that gives new files the directory's group, are the server's affair.
    [Fact(Timeout = 30_000)]
    public async Task Preserved_permissions_are_exact_for_directories_that_were_there_too()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no file modes.");
        WriteWithModes("tree/shared", "777", "tree/shared/a", "666");
        WriteWithModes("tree/closed", "555", "tree/closed/b", "400");
        WriteWithModes("tree/theirs", "751", "tree/theirs/c", "640");
        _files.AddDirectory("up/theirs", Mode("2700"));
        await using SftpPair pair = await SftpPair.OpenAsync(_files);

        SftpTreeResult result = await UploadAsync(pair, new SftpTransferOptions { PreservePermissions = true });

        Assert.Equal(["3 files, 0 unchanged, 4 directories, 3 bytes, 0 problems"], result.Lines(_folder));
        Assert.Equal(Mode("777"), BitsOf("up/shared"));
        Assert.Equal(Mode("666"), BitsOf("up/shared/a"));
        Assert.Equal(Mode("555"), BitsOf("up/closed"));
        Assert.Equal(Mode("400"), BitsOf("up/closed/b"));
        Assert.Equal(Mode("2751"), BitsOf("up/theirs"));
        Assert.Equal(Mode("640"), BitsOf("up/theirs/c"));
    }

    // Such a server opens each new directory to everybody, whatever it is asked for.
    [Fact(Timeout = 30_000)]
    public async Task A_private_folder_is_closed_to_others_before_a_file_goes_in()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no file modes.");
        WriteWithModes("tree/private", "700", "tree/private/a", "600");
        var options = new SftpServerPeerOptions { Habits = SftpServerHabits.IgnoresPermissions };
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options);
        await UploadAsync(pair);
        Assert.Equal(Mode("700"), BitsOf("up/private"));
        Assert.Equal(Mode("600"), BitsOf("up/private/a"));

        string[] asked = pair.Asked;
        int opened = Array.FindIndex(asked, static request => request.StartsWith("Open up/private/", StringComparison.Ordinal));
        Assert.InRange(Array.IndexOf(asked, "SetStat up/private"), 1, opened);
    }

    // No WRITE is answered before three files are open, and a fourth is not opened while those are.
    [Fact(Timeout = 30_000)]
    public async Task As_many_files_move_at_a_time_as_the_options_say()
    {
        for (int i = 0; i < 12; i++)
        {
            _folder.Write(string.Create(CultureInfo.InvariantCulture, $"tree/{i}"), "1"u8);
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
                    case SftpMessageType.Write:
                        return new SftpPeerAnswer(request.Serve()) { After = enough.Task };
                    case SftpMessageType.Close:
                        open--;
                        return null;
                    default:
                        return null;
                }
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options);
        SftpTreeResult result = await UploadAsync(pair, new SftpTransferOptions { MaxConcurrentFiles = 3 });
        Assert.Equal(["12 files, 0 unchanged, 1 directories, 12 bytes, 0 problems"], result.Lines(_folder));
        Assert.Equal(3, most);
    }

    [Fact(Timeout = 30_000)]
    public async Task Progress_tells_the_end_of_each_file_and_adds_them_up()
    {
        string first = _folder.Write("tree/a", new byte[100_000]);
        string second = _folder.Write("tree/sub/b", "22"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        var progress = new SftpTreeProgress();
        await pair.Client.UploadTreeAsync(_folder.Tree, "up", progress: progress, cancellationToken: Token);

        List<SftpProgress> reports = progress.Reports;
        Assert.Contains(reports, report => report.Path == first && report is { FileBytes: 100_000, FileLength: 100_000 });
        Assert.Contains(reports, report => report.Path == second && report is { FileBytes: 2, FileLength: 2 });
        Assert.Equal((2, 100_002L), (reports[^1].FilesCompleted, reports[^1].BytesTransferred));
    }

    private static UnixFileMode Mode(string octal) => SftpTreeFace.Mode(octal);

    private Task<SftpTreeResult> UploadAsync(SftpPair pair, SftpTransferOptions? options = null) =>
        pair.Client.UploadTreeAsync(_folder.Tree, "up", options, cancellationToken: Token);

    // What the server has.
    private UnixFileMode? BitsOf(string path) => _files.Find(path)?.Permissions;

    private DateTime? TimeOf(string path) => _files.Find(path)?.LastWriteTime?.UtcDateTime;

    // As far as the system has such attributes.
    private void Hide(string path)
    {
        string entry = _folder.PathOf(path);
        File.SetAttributes(entry, File.GetAttributes(entry) | FileAttributes.Hidden | FileAttributes.System);
    }

    private void WriteAt(string path, ReadOnlySpan<byte> content, DateTime time) =>
        File.SetLastWriteTimeUtc(_folder.Write(path, content), time);

    // The folder's last, because it may allow no file any more.
    private void WriteWithModes(string folder, string folderMode, string file, string fileMode)
    {
        _folder.Write(file, "1"u8);
        _folder.SetBits(file, Mode(fileMode));
        _folder.SetBits(folder, Mode(folderMode));
    }
}
