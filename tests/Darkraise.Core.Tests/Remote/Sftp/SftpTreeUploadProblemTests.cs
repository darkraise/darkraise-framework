using System.Globalization;
using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;

namespace Darkraise.Tests.Remote.Sftp;

// What an upload leaves out of a tree and says so, what goes wrong with one entry and lets the others go on, and what ends the
// whole call.
public sealed class SftpTreeUploadProblemTests : IDisposable
{
    private readonly SftpTreeFolderForTests _folder = new();
    private readonly SftpPeerFiles _files = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // What arrived, relative and in ordinal order.
    private string[] Arrived => [.. _files.ContentsOf("up").Select(static line => line.Split(' ')[0])];

    public void Dispose() => _folder.Dispose();

    [Fact(Timeout = 30_000)]
    public async Task Links_are_passed_over()
    {
        Write("tree/a", "outside/b");
        _folder.AddLink("tree/file", "a", toFolder: false);
        _folder.AddLink("tree/folder", "../outside", toFolder: true);
        _folder.AddLink("tree/nowhere", "none", toFolder: false);
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        SftpTreeResult result = await UploadAsync(pair);
        Assert.Equal(
            [
                "1 files, 0 unchanged, 1 directories, 1 bytes, 3 problems",
                "LinkSkipped tree/file",
                "LinkSkipped tree/folder",
                "LinkSkipped tree/nowhere",
            ],
            result.Lines(_folder)
        );
        Assert.Equal(["a"], Arrived);
    }

    [Fact(Timeout = 30_000)]
    public async Task Folders_that_lie_too_deep_are_not_made()
    {
        Write("tree/1/a", "tree/1/2/b", "tree/1/2/3/c", "tree/1/2/3/4/d");
        RemoteLimits limits = RemoteLimits.Default with { MaxDirectoryDepth = 2 };
        await using SftpPair pair = await SftpPair.OpenAsync(_files, settings: SftpFace.Settings(limits: limits));
        SftpTreeResult result = await UploadAsync(pair);
        Assert.Equal(["2 files, 0 unchanged, 3 directories, 2 bytes, 1 problems", "TooDeep tree/1/2/3"], result.Lines(_folder));
        Assert.Equal(["1/", "1/2/", "1/2/b", "1/a"], Arrived);
    }

    [Fact(Timeout = 30_000)]
    public async Task Files_that_are_there_stay_when_none_may_be_replaced()
    {
        Write("tree/a", "tree/b", "tree/sub/a");
        _files.AddFile("up/a", "theirs"u8);
        _files.AddFile("up/sub/a", "theirs"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        SftpTreeResult result = await UploadAsync(pair, new SftpTransferOptions { Overwrite = false });
        Assert.Equal(
            ["1 files, 0 unchanged, 2 directories, 1 bytes, 2 problems", "Exists tree/a", "Exists tree/sub/a"],
            result.Lines(_folder)
        );
        Assert.Equal("theirs"u8, _files.Read("up/a"));
        Assert.Equal("theirs"u8, _files.Read("up/sub/a"));
        Assert.Equal(["a", "b", "sub/", "sub/a"], Arrived);
    }

    // One whose WRITE is refused, one in a directory that takes no file, two whose place is taken there by something of the other
    // kind, and one that a program here keeps for itself.
    [Fact(Timeout = 30_000)]
    public async Task One_entry_that_fails_stops_none_of_the_others()
    {
        Write("tree/broken", "tree/closed/x", "tree/file", "tree/folder/x", "tree/held", "tree/sub/b", "tree/z");
        _files.AddDirectory("up/closed", SftpTreeFace.Mode("555"));
        _files.AddDirectory("up/file");
        _files.AddFiles("up/folder");
        await using var held = new FileStream(_folder.PathOf("tree/held"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var options = new SftpServerPeerOptions
        {
            Script = static request =>
                IsWriteTo(request, "up/broken") ? request.Refuse(SftpError.Failure, "The disk is full.") : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options);
        SftpTreeResult result = await UploadAsync(pair);
        Assert.Equal(
            [
                "2 files, 0 unchanged, 3 directories, 2 bytes, 5 problems",
                "Failed tree/broken (Failure)",
                "Failed tree/closed/x (PermissionDenied)",
                "Failed tree/file (Failure)",
                "Failed tree/folder (FileAlreadyExists)",
                "Failed tree/held (IOException)",
            ],
            result.Lines(_folder)
        );
        await pair.SettleAsync();
        Assert.Equal(["closed/", "file/", "folder", "sub/", "sub/b", "z"], Arrived);
    }

    // Such a server gives nobody a name that is taken, so the old file goes aside first and is deleted last. That this is refused
    // for one of them is no reason to leave out the others. The log names the files too, for a result can be lost.
    [Fact(Timeout = 30_000)]
    public async Task An_old_file_that_cannot_be_deleted_is_the_problem_of_one_entry()
    {
        Write("tree/a", "tree/b", "tree/sub/c");
        _files.AddFile("up/a", "old"u8);
        _files.AddFile("up/b", "old"u8);
        SftpServerPeerOptions options = SftpFace.Without(
            SftpExtensions.PosixRename,
            script: static request =>
                request.Type == SftpMessageType.Remove && request.Path?.StartsWith("up/a.", StringComparison.Ordinal) == true
                    ? request.Refuse(SftpError.PermissionDenied)
                    : null
        );
        var logger = new RecordingLogger();
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options, SftpFace.Settings(logger));
        SftpTreeResult result = await UploadAsync(pair);
        Assert.Equal(
            ["2 files, 0 unchanged, 2 directories, 2 bytes, 1 problems", "Failed tree/a (SftpReplaceException)"],
            result.Lines(_folder)
        );
        string aside = Assert.Single(Arrived, static name => name.StartsWith("a.", StringComparison.Ordinal));
        Assert.Contains(aside, Assert.Single(result.Problems).Failure!.Message, StringComparison.Ordinal);
        Assert.Contains(aside, Assert.Single(logger.Warnings()), StringComparison.Ordinal);
        Assert.Equal("old"u8, _files.Read($"up/{aside}"));
        Assert.Equal(["a", aside, "b", "sub/", "sub/c"], Arrived);
        Assert.Equal("1"u8, _files.Read("up/a"));
        Assert.Equal("1"u8, _files.Read("up/b"));
    }

    [Fact(Timeout = 30_000)]
    public async Task A_file_that_changes_while_it_moves_arrives_and_is_reported()
    {
        Write("tree/a", "tree/log");
        string log = _folder.PathOf("tree/log");
        bool hasChanged = false;
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (!hasChanged && IsWriteTo(request, "up/log"))
                {
                    hasChanged = true;
                    File.AppendAllText(log, "2");
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options);
        SftpTreeResult result = await UploadAsync(pair);
        Assert.Equal(2, result.FileCount);
        SftpTransferProblem problem = Assert.Single(result.Problems);
        Assert.Equal((log, SftpProblemKind.SourceChanged), (problem.Path, problem.Kind));
        Assert.Equal(["a", "log"], Arrived);
    }

    [Fact(Timeout = 30_000)]
    public async Task Times_that_the_server_refuses_cost_no_file_and_are_reported()
    {
        Write("tree/sub/a");
        var options = new SftpServerPeerOptions
        {
            Script = static request =>
                request.Type is SftpMessageType.FSetStat or SftpMessageType.SetStat || request.Extension == "lsetstat@openssh.com"
                    ? request.Refuse(SftpError.PermissionDenied)
                    : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options);
        SftpTreeResult result = await UploadAsync(pair, new SftpTransferOptions { PreserveTimes = true });
        Assert.Equal(
            [
                "1 files, 0 unchanged, 2 directories, 1 bytes, 3 problems",
                "AttributesRefused tree (PermissionDenied)",
                "AttributesRefused tree/sub (PermissionDenied)",
                "AttributesRefused tree/sub/a",
            ],
            result.Lines(_folder)
        );
        Assert.Equal(["sub/", "sub/a"], Arrived);
    }

    // Windows alone lets a name hold half of a character. The third one is what a download makes of a byte that belongs to no
    // text, and it goes back as that byte.
    [Fact(Timeout = 30_000)]
    public async Task A_name_that_cannot_be_sent_is_passed_over()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "No other system can have such a name.");
        Write("tree/a\uD83D", "tree/b\uDC00/x", "tree/c\uDCFF");
        var logger = new RecordingLogger();
        await using SftpPair pair = await SftpPair.OpenAsync(_files, settings: SftpFace.Settings(logger));
        SftpTreeResult result = await UploadAsync(pair);
        Assert.Equal(
            [
                "1 files, 0 unchanged, 1 directories, 1 bytes, 2 problems",
                "NameRefused tree/a\uD83D (ArgumentException)",
                "NameRefused tree/b\uDC00 (ArgumentException)",
            ],
            result.Lines(_folder)
        );
        Assert.Equal(["c\uDCFF"], Arrived);
        string warning = Assert.Single(logger.Warnings());
        Assert.Contains("passed over: 2, the first of them", warning, StringComparison.Ordinal);
    }

    [Theory(Timeout = 30_000)]
    [InlineData("none/up", SftpError.NoSuchFile)]
    [InlineData("closed/up", SftpError.PermissionDenied)]
    [InlineData("file", SftpError.FileAlreadyExists)]
    public async Task A_directory_that_cannot_be_made_fails_the_call(string path, SftpError reason)
    {
        Write("tree/a");
        _files.AddDirectory("closed", SftpTreeFace.Mode("555"));
        _files.AddFiles("file");
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        SftpException refused = await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.UploadTreeAsync(_folder.Tree, path, cancellationToken: Token)
        );
        Assert.Equal(reason, refused.Reason);
        Assert.Equal(path, refused.Path);
        Assert.Empty(pair.AskedFor("Open"));
    }

    [Fact(Timeout = 30_000)]
    public async Task Without_its_root_there_is_no_tree()
    {
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => UploadAsync(pair));
        Write("tree");
        await Assert.ThrowsAnyAsync<IOException>(() => UploadAsync(pair));
        Assert.Empty(pair.Asked);
    }

    // Forty-nine files were opened before, and with eight at a time no more than seven of them were still under way. What those
    // have left on the server nobody can delete any more.
    [Fact(Timeout = 30_000)]
    public async Task The_end_of_the_connection_ends_the_tree_with_its_cause()
    {
        WriteHundredFiles();
        var cause = new RemoteConnectionException("The cable was cut.", isTransient: true);
        SftpServerPeer? peer = null;
        int opened = 0;
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type == SftpMessageType.Open && ++opened == 50)
                {
                    peer!.End(cause);
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options);
        peer = pair.Peer;
        Assert.Same(cause, await Assert.ThrowsAsync<RemoteConnectionException>(() => UploadAsync(pair)));

        string[] whole = [.. _files.ContentsOf("up").Where(static line => !line.Contains(".part ", StringComparison.Ordinal))];
        Assert.InRange(whole.Length, 42, 49);
        Assert.Empty(whole.Except(_folder.ContentsOf("tree"), StringComparer.Ordinal));
    }

    // Two old files are on their way aside, and only one failure can be thrown. The other one is in the log, because nobody else
    // could say where that file is.
    [Fact(Timeout = 30_000)]
    public async Task Each_replacement_that_the_end_of_the_connection_cuts_off_is_told()
    {
        Write("tree/a", "tree/b");
        _files.AddFile("up/a", "old"u8);
        _files.AddFile("up/b", "old"u8);
        SftpServerPeer? peer = null;
        int begun = 0;
        SftpServerPeerOptions options = SftpFace.Without(
            SftpExtensions.PosixRename,
            script: request =>
            {
                if (request.NewPath?.EndsWith(".old", StringComparison.Ordinal) != true)
                {
                    return null;
                }

                begun++;
                if (begun == 2)
                {
                    peer!.End(new RemoteConnectionException("The cable was cut.", isTransient: true));
                }

                return new SftpPeerAnswer();
            }
        );
        var logger = new RecordingLogger();
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options, SftpFace.Settings(logger));
        peer = pair.Peer;
        SftpReplaceException thrown = await Assert.ThrowsAsync<SftpReplaceException>(() => UploadAsync(pair).WaitAsync(Token));
        string[] told = [thrown.Message, Assert.Single(logger.Warnings())];
        Assert.Single(told, static text => text.Contains("up/a.", StringComparison.Ordinal));
        Assert.Single(told, static text => text.Contains("up/b.", StringComparison.Ordinal));
    }

    // It ends before the server does what it was asked, or behind that and before the answer. This server gives nobody a name
    // that is taken, so each old file goes aside before the new one gets its name. Until then its content is there, whole, and
    // where it has another name the caller was told so.
    [Theory(Timeout = 60_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_connection_may_end_at_any_request_and_no_old_file_is_lost(bool isDone)
    {
        Write("tree/a", "tree/sub/b");
        int last = 0;
        bool isCut;
        do
        {
            last++;
            isCut = false;
            var files = new SftpPeerFiles();
            files.AddFile("up/a", "old"u8);
            files.AddFile("up/sub/b", "old"u8);
            var cause = new RemoteConnectionException("The cable was cut.", isTransient: true);
            SftpServerPeer? peer = null;
            int count = 0;
            SftpServerPeerOptions options = SftpFace.Without(
                SftpExtensions.PosixRename,
                script: request =>
                {
                    if (peer is null || ++count != last)
                    {
                        return null;
                    }

                    isCut = true;
                    if (isDone)
                    {
                        request.Serve();
                    }

                    peer.End(cause);
                    return null;
                }
            );
            var logger = new RecordingLogger();
            await using SftpPair pair = await SftpPair.OpenAsync(files, options, SftpFace.Settings(logger));
            peer = pair.Peer;
            Exception? thrown = await Record.ExceptionAsync(() => UploadAsync(pair));

            Assert.True(thrown is null || thrown == cause || thrown.InnerException == cause, thrown?.ToString());
            string told = thrown?.Message + string.Join('\n', logger.Warnings());
            bool isWhole = ExpectOldOrNew(files, "up/a", told) & ExpectOldOrNew(files, "up/sub/b", told);
            Assert.True(isWhole || thrown is not null, "The call says that all is well.");
        } while (isCut);

        // Each file alone takes more than five.
        Assert.InRange(last, 10, 100);
    }

    // No OPEN from the twentieth on gets an answer, so the call cannot come to its end by itself.
    [Fact(Timeout = 30_000)]
    public async Task A_cancelled_tree_leaves_whole_files_and_a_client_that_works()
    {
        WriteHundredFiles();
        using var cancelling = CancellationTokenSource.CreateLinkedTokenSource(Token);
        int opened = 0;
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type != SftpMessageType.Open || ++opened < 20)
                {
                    return null;
                }

                // Its callbacks run elsewhere, and not inside the server.
                _ = cancelling.CancelAsync();
                return new SftpPeerAnswer();
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options);
        OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            pair.Client.UploadTreeAsync(_folder.Tree, "up", cancellationToken: cancelling.Token)
        );
        Assert.Equal(cancelling.Token, cancelled.CancellationToken);

        // A file whose OPEN nobody waited for any more is taken away once the answer has come.
        await pair.SettleAsync(() => _files.Partials().Length == 0);
        string[] whole = _files.ContentsOf("up");
        Assert.InRange(whole.Length, 12, 19);
        Assert.Empty(whole.Except(_folder.ContentsOf("tree"), StringComparer.Ordinal));
    }

    [Fact(Timeout = 30_000)]
    public async Task A_token_that_is_cancelled_already_asks_the_server_nothing()
    {
        Write("tree/a");
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            pair.Client.UploadTreeAsync(_folder.Tree, "up", cancellationToken: new CancellationToken(canceled: true))
        );
        Assert.Empty(pair.Asked);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_client_that_was_disposed_uploads_nothing()
    {
        Write("tree/a");
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        await pair.Client.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => UploadAsync(pair));
        Assert.Empty(_files.Paths);
    }

    [Theory(Timeout = 30_000)]
    [InlineData(null, "up", "localPath")]
    [InlineData("", "up", "localPath")]
    [InlineData("folder", null, "remotePath")]
    [InlineData("folder", "", "remotePath")]
    [InlineData("folder", "a\0b", "remotePath")]
    [InlineData("folder", "a\uD83D", "remotePath")]
    public async Task A_path_that_is_none_is_refused_at_once(string? localPath, string? remotePath, string parameter)
    {
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        ArgumentException refused = Assert.ThrowsAny<ArgumentException>(() =>
        {
            _ = pair.Client.UploadTreeAsync(localPath!, remotePath!, cancellationToken: Token);
        });
        Assert.Equal(parameter, refused.ParamName);
        Assert.Empty(pair.Asked);
    }

    // To write a file in place leaves nothing beside it that a later call could go on with.
    [Theory(Timeout = 30_000)]
    [InlineData(true, 8, nameof(SftpTransferOptions.InPlace))]
    [InlineData(false, 0, nameof(SftpTransferOptions.MaxConcurrentFiles))]
    [InlineData(false, 65, nameof(SftpTransferOptions.MaxConcurrentFiles))]
    public async Task Options_that_no_upload_can_have_are_refused_at_once(bool isInPlace, int files, string property)
    {
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        var options = new SftpTransferOptions
        {
            InPlace = isInPlace,
            Resume = true,
            MaxConcurrentFiles = files,
        };
        ArgumentException refused = Assert.Throws<ArgumentException>(() =>
        {
            _ = UploadAsync(pair, options);
        });
        Assert.StartsWith(property, refused.Message, StringComparison.Ordinal);
        Assert.Empty(pair.Asked);
    }

    // Whether the new content is there under the name. Else the old one is, under this name or one that was told.
    private static bool ExpectOldOrNew(SftpPeerFiles files, string path, string told)
    {
        byte[]? present = files.Find(path) is null ? null : files.Read(path);
        if (present is [(byte)'1'])
        {
            return true;
        }

        if (present is null)
        {
            string start = $"{SftpPeerFiles.Home}/{path}.";
            string aside = Assert.Single(
                files.Paths,
                other => other.StartsWith(start, StringComparison.Ordinal) && other.EndsWith(".old", StringComparison.Ordinal)
            );
            Assert.Contains(SftpPath.GetFileName(aside), told, StringComparison.Ordinal);
            present = files.Read(aside);
        }

        Assert.Equal("old"u8, present);
        return false;
    }

    // The file that is written has another name until it is whole, which begins with the one it gets.
    private static bool IsWriteTo(SftpPeerRequest request, string path) =>
        request.Type == SftpMessageType.Write && request.Path?.StartsWith(path, StringComparison.Ordinal) == true;

    private Task<SftpTreeResult> UploadAsync(SftpPair pair, SftpTransferOptions? options = null) =>
        pair.Client.UploadTreeAsync(_folder.Tree, "up", options, cancellationToken: Token);

    // Files of one byte.
    private void Write(params string[] paths)
    {
        foreach (string path in paths)
        {
            _folder.Write(path, "1"u8);
        }
    }

    private void WriteHundredFiles()
    {
        for (int i = 0; i < 100; i++)
        {
            byte[] content = new byte[1_000 + i];
            SftpPeerFiles.FillPattern(i, content);
            _folder.Write(string.Create(CultureInfo.InvariantCulture, $"tree/{i:D2}"), content);
        }
    }
}
