using System.Globalization;
using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;

namespace Darkraise.Tests.Remote.Sftp;

// What a download leaves out of a tree and says so, what goes wrong with one entry and lets the others go on, and what ends the
// whole call.
public sealed class SftpTreeDownloadProblemTests : IDisposable
{
    private readonly SftpTreeFolderForTests _folder = new();
    private readonly SftpPeerFiles _files = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Dispose();

    [Fact(Timeout = 30_000)]
    public async Task Links_are_passed_over()
    {
        _files.AddFiles("tree/a", "outside/b");
        _files.AddLink("tree/file", "a");
        _files.AddLink("tree/folder", "../outside");
        _files.AddLink("tree/nowhere", "none");
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        SftpTreeResult result = await DownloadAsync(pair);
        Assert.Equal(
            [
                "1 files, 0 unchanged, 1 directories, 1 bytes, 3 problems",
                "LinkSkipped tree/file",
                "LinkSkipped tree/folder",
                "LinkSkipped tree/nowhere",
            ],
            result.Lines()
        );
        Assert.Equal(["tree", "tree/a"], _folder.Paths);
    }

    // Who may write to the folder can have put one there, to lead the server's files elsewhere. A file takes the place of a link,
    // and what that leads to stays as it is.
    [Fact(Timeout = 30_000)]
    public async Task A_local_link_in_the_tree_is_not_gone_through()
    {
        _files.AddFiles("tree/a", "tree/sub/b", "tree/sub/deep/c");
        _folder.Write("guard", "guard"u8);
        Directory.CreateDirectory(_folder.PathOf("outside/deep"));
        _folder.AddLink("tree/a", "../guard", toFolder: false);
        _folder.AddLink("tree/sub", "../outside", toFolder: true);
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        SftpTreeResult result = await DownloadAsync(pair);
        Assert.Equal(["1 files, 0 unchanged, 1 directories, 1 bytes, 1 problems", "LocalLink tree/sub"], result.Lines());
        Assert.Equal(["guard", "outside", "outside/deep", "tree", "tree/a", "tree/sub"], _folder.Paths);
        Assert.Equal("guard", _folder.Read("guard"));
        Assert.Equal("1", _folder.Read("tree/a"));
        Assert.Null(new FileInfo(_folder.PathOf("tree/a")).LinkTarget);
    }

    // A Windows volume that keeps short names gives the first file "LONGFI~1.TXT" beside its own, and that is what the second one
    // is called. It was free when the directory was listed, and the second call finds it taken. On any other volume both arrive.
    [Fact(Timeout = 30_000)]
    public async Task A_file_with_the_short_name_of_another_one_does_not_take_its_place()
    {
        _files.AddFile("tree/longfilename.txt", "long"u8);
        _files.AddFile("tree/longfi~1.txt", "short"u8);
        _files.AddFile("tree/z", "last"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        for (int i = 0; i < 2; i++)
        {
            SftpTreeResult result = await DownloadAsync(pair, new SftpTransferOptions { MaxConcurrentFiles = 1 });
            Assert.Equal("long", _folder.Read("tree/longfilename.txt"));
            Assert.Equal("last", _folder.Read("tree/z"));
            Assert.Equal(3, result.FileCount + result.ProblemCount);
            Assert.All(
                result.Problems,
                static problem => Assert.Equal(("tree/longfi~1.txt", SftpProblemKind.NameCollision), (problem.Path, problem.Kind))
            );
        }
    }

    // A folder to drop files into. What is new arrives in it, and what is there stays, also where Windows hides the file itself
    // and says that nothing has the name.
    [Fact(Timeout = 30_000)]
    public async Task A_folder_that_may_not_be_listed_takes_new_files_and_loses_none()
    {
        _files.AddFiles("tree/hidden", "tree/new", "tree/old", "tree/sub/deep");
        _folder.Write("tree/hidden", "hidden"u8);
        _folder.Write("tree/old", "old"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        SftpTreeResult result;
        using (_folder.CloseToEyes("tree", "tree/hidden"))
        {
            result = await DownloadAsync(pair);
        }

        Assert.Equal((2, 2, 2), (result.FileCount, result.DirectoryCount, result.ProblemCount));
        Assert.Equal(
            ["NameCollision tree/hidden", "NameCollision tree/old"],
            result.Lines()[1..].Select(static line => line.Split(" (")[0])
        );
        Assert.Equal(["tree", "tree/hidden", "tree/new", "tree/old", "tree/sub", "tree/sub/deep"], _folder.Paths);
        Assert.Equal(["hidden", "1", "old"], new[] { "tree/hidden", "tree/new", "tree/old" }.Select(_folder.Read));
    }

    // As on a disk that takes two names for one: "b" was free when the directory was listed, and has a file by the time that its
    // own turn comes, or that its last byte has. The disk of the test has no such names, so somebody else's file stands in.
    [Theory(Timeout = 30_000)]
    [InlineData("tree/a", false)]
    [InlineData("tree/a", true)]
    [InlineData("tree/b", false)]
    [InlineData("tree/b", true)]
    public async Task A_file_that_has_taken_a_free_name_is_not_replaced(string during, bool resume)
    {
        _files.AddFiles("tree/a", "tree/b", "tree/c");
        _folder.Write("tree/a", "old"u8);
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type == SftpMessageType.Read && request.Path == during)
                {
                    _folder.Write("tree/b", "other"u8);
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options);
        SftpTreeResult result = await DownloadAsync(
            pair,
            new SftpTransferOptions
            {
                MaxConcurrentFiles = 1,
                Resume = resume,
                PreserveTimes = resume,
            }
        );
        Assert.Equal((2, 1), (result.FileCount, result.ProblemCount));
        Assert.Equal(["NameCollision tree/b"], result.Lines()[1..].Select(static line => line.Split(" (")[0]));
        Assert.Equal(["tree", "tree/a", "tree/b", "tree/c"], _folder.Paths);
        Assert.Equal(["1", "other", "1"], new[] { "tree/a", "tree/b", "tree/c" }.Select(_folder.Read));
    }

    // The same of a directory: what is there may be that of another name.
    [Fact(Timeout = 30_000)]
    public async Task A_directory_that_has_taken_a_free_name_is_not_gone_into()
    {
        _files.AddFiles("tree/a/1", "tree/b/2", "tree/c/3");
        Directory.CreateDirectory(_folder.PathOf("tree/c"));
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type == SftpMessageType.OpenDir && request.Path == "tree/a")
                {
                    _folder.Write("tree/b/other", "other"u8);
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options);
        SftpTreeResult result = await DownloadAsync(pair);
        Assert.Equal(["NameCollision tree/b"], result.Lines()[1..].Select(static line => line.Split(" (")[0]));
        Assert.Equal(["tree", "tree/a", "tree/a/1", "tree/b", "tree/b/other", "tree/c", "tree/c/3"], _folder.Paths);
    }

    // Some servers clean a path and call it the real one. A link that leads back would be a new directory on every level. The
    // second server says of nothing what it is, so there links to directories are always followed.
    [Theory(Timeout = 30_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_link_that_the_server_does_not_resolve_is_not_followed(bool saysTypes)
    {
        _files.AddFiles("outside/x", "tree/a", "tree/sub/b");
        _files.AddLink("tree/back", ".");
        _files.AddLink("tree/other", "../outside");
        SftpServerPeerOptions options = RealPaths(
            static path => $"{SftpPeerFiles.Home}/{path}",
            saysTypes ? SftpServerHabits.None : SftpServerHabits.NoPermissions
        );
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options);
        SftpTreeResult result = await DownloadAsync(pair, new SftpTransferOptions { FollowLinks = true });
        Assert.Equal(
            ["2 files, 0 unchanged, 2 directories, 2 bytes, 2 problems", "Failed tree/back", "Failed tree/other"],
            result.Lines().Select(static line => line.Split(" (")[0])
        );
        Assert.All(
            result.Problems,
            static problem => Assert.Contains("does not say what it leads to", problem.Failure!.Message, StringComparison.Ordinal)
        );
        Assert.Equal(["tree", "tree/a", "tree/sub", "tree/sub/b"], _folder.Paths);
    }

    // A server that gives each path another name says nothing false that could be seen in it. What it lists tells.
    [Fact(Timeout = 30_000)]
    public async Task A_directory_that_holds_what_one_above_it_does_is_a_loop_whatever_its_real_path()
    {
        _files.AddFiles("tree/a", "tree/sub/b");
        _files.AddLink("tree/sub/back", "..");
        int count = 0;
        await using SftpPair pair = await SftpPair.OpenAsync(_files, RealPaths(_ => $"/{Interlocked.Increment(ref count)}"));
        SftpTreeResult result = await DownloadAsync(pair, new SftpTransferOptions { FollowLinks = true });
        Assert.Equal(["2 files, 0 unchanged, 2 directories, 2 bytes, 1 problems", "LinkLoop tree/sub/back"], result.Lines());
        Assert.Equal(["tree", "tree/a", "tree/sub", "tree/sub/b"], _folder.Paths);
    }

    // And where a log grows meanwhile, no two listings are the same.
    [Fact(Timeout = 30_000)]
    public async Task No_more_than_eight_links_are_followed_one_inside_the_other()
    {
        _files.AddFiles("tree/log");
        _files.AddLink("tree/x", ".");
        int count = 0;
        SftpServerPeerOptions options = RealPaths(_ => $"/{Interlocked.Increment(ref count)}");
        Func<SftpPeerRequest, SftpPeerAnswer?> real = options.Script!;
        int listed = 0;
        await using SftpPair pair = await SftpPair.OpenAsync(
            _files,
            new SftpServerPeerOptions
            {
                Script = request =>
                {
                    if (request.Type == SftpMessageType.OpenDir)
                    {
                        _files.AddFile("tree/log", new byte[++listed]);
                    }

                    return real(request);
                },
            }
        );
        SftpTreeResult result = await DownloadAsync(pair, new SftpTransferOptions { FollowLinks = true });
        string deepest = $"tree{string.Concat(Enumerable.Repeat("/x", 9))}";
        Assert.Equal((9, 9), (result.FileCount, result.DirectoryCount));
        Assert.Equal(
            [$"TooDeep {deepest}"],
            result.Lines()[1..].Where(static line => !line.StartsWith("SourceChanged ", StringComparison.Ordinal))
        );
    }

    // To open a pipe would hold up the server until somebody writes to it.
    [Fact(Timeout = 30_000)]
    public async Task What_is_neither_a_file_nor_a_directory_is_never_opened()
    {
        _files.AddDirectory("tree");
        var pipe = new SftpAttributes { Type = SftpFileType.Other, Length = 0 };
        var link = new SftpAttributes { Type = SftpFileType.SymbolicLink };
        bool isListed = false;
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                switch (request.Type)
                {
                    case SftpMessageType.ReadDir when !isListed:
                        isListed = true;
                        return new SftpPeerAnswer(
                            SftpPeerMessages.Names(request.Id, new SftpPeerName("pipe", pipe), new SftpPeerName("link", link))
                        );
                    case SftpMessageType.ReadDir:
                        return request.Refuse(SftpError.EndOfFile);
                    case SftpMessageType.Stat when request.Path == "tree/link":
                        return new SftpPeerAnswer(SftpPeerMessages.Attributes(request.Id, pipe));
                    default:
                        return null;
                }
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options);
        SftpTreeResult result = await DownloadAsync(pair, new SftpTransferOptions { FollowLinks = true });
        Assert.Equal(
            ["0 files, 0 unchanged, 1 directories, 0 bytes, 2 problems", "NotRegular tree/link", "NotRegular tree/pipe"],
            result.Lines()
        );
        Assert.Empty(pair.AskedFor("Open"));
    }

    [Fact(Timeout = 30_000)]
    public async Task Directories_that_lie_too_deep_are_not_even_listed()
    {
        _files.AddFiles("tree/1/a", "tree/1/2/b", "tree/1/2/3/c", "tree/1/2/3/4/d");
        RemoteLimits limits = RemoteLimits.Default with { MaxDirectoryDepth = 2 };
        await using SftpPair pair = await SftpPair.OpenAsync(_files, settings: SftpFace.Settings(limits: limits));
        SftpTreeResult result = await DownloadAsync(pair);
        Assert.Equal(["2 files, 0 unchanged, 3 directories, 2 bytes, 1 problems", "TooDeep tree/1/2/3"], result.Lines());
        Assert.Equal(["OpenDir tree", "OpenDir tree/1", "OpenDir tree/1/2"], pair.AskedFor("OpenDir"));
    }

    // Every entry that still waits counts, on whatever level: as one, and as 64 bytes and two for each character of its name. The
    // most of them wait when the first directory is listed, its own three and the seven beside it.
    [Theory(Timeout = 30_000)]
    [InlineData(nameof(RemoteLimits.MaxDirectoryEntries))]
    [InlineData(nameof(RemoteLimits.MaxDirectoryBytes))]
    public async Task What_waits_on_all_levels_together_stays_under_a_limit(string limit)
    {
        foreach (char directory in "abcdefgh")
        {
            _files.AddFiles([.. "123".Select(file => PathOf(directory, file))]);
        }

        RemoteLimits limits =
            limit == nameof(RemoteLimits.MaxDirectoryEntries)
                ? RemoteLimits.Default with
                {
                    MaxDirectoryEntries = 10,
                }
                : RemoteLimits.Default with
                {
                    MaxDirectoryBytes = 10 * (64 + 2 * 36),
                };
        var logger = new RecordingLogger();
        await using SftpPair pair = await SftpPair.OpenAsync(_files, settings: SftpFace.Settings(logger, limits));
        SftpTreeResult result = await DownloadAsync(pair);
        Assert.Equal(["24 files, 0 unchanged, 9 directories, 24 bytes, 0 problems"], result.Lines());
        Assert.Empty(logger.Warnings());

        _files.AddFiles(PathOf('a', '4'));
        RemoteProtocolException passed = await Assert.ThrowsAsync<RemoteProtocolException>(() => DownloadAsync(pair));
        Assert.Equal(limit, passed.Limit);
        Assert.Contains(limit, Assert.Single(logger.Warnings()), StringComparison.Ordinal);
        await pair.SettleAsync();

        static string PathOf(char directory, char file) => $"tree/{new string(directory, 36)}/{new string(file, 36)}";
    }

    [Fact(Timeout = 30_000)]
    public async Task Files_that_are_there_stay_when_none_may_be_replaced()
    {
        _files.AddFiles("tree/a", "tree/b", "tree/sub/a");
        _folder.Write("tree/a", "mine"u8);
        _folder.Write("tree/sub/a", "mine"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        SftpTreeResult result = await DownloadAsync(pair, new SftpTransferOptions { Overwrite = false });
        Assert.Equal(
            ["1 files, 0 unchanged, 2 directories, 1 bytes, 2 problems", "Exists tree/a", "Exists tree/sub/a"],
            result.Lines()
        );
        Assert.Equal("mine", _folder.Read("tree/a"));
        Assert.Equal(["Open tree/b"], pair.AskedFor("Open"));
    }

    // Two that the server's user may not read, one that breaks off, a directory whose listing does, and two whose place is taken
    // here by something of the other kind.
    [Fact(Timeout = 30_000)]
    public async Task One_entry_that_fails_stops_none_of_the_others()
    {
        _files.AddFiles("tree/broken", "tree/file", "tree/folder/x", "tree/half/x", "tree/locked/x", "tree/sub/b", "tree/z");
        _files.AddFile("tree/closed", "1"u8, UnixFileMode.None);
        _files.AddDirectory("tree/locked", UnixFileMode.None);
        Directory.CreateDirectory(_folder.PathOf("tree/file"));
        _folder.Write("tree/folder", "mine"u8);
        int listed = 0;
        var options = new SftpServerPeerOptions
        {
            Script = request =>
                request switch
                {
                    { Type: SftpMessageType.Read, Path: "tree/broken" } => request.Refuse(SftpError.Failure),
                    { Type: SftpMessageType.ReadDir, Path: "tree/half" } when listed++ > 0 => request.Refuse(SftpError.Failure),
                    _ => null,
                },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options);
        SftpTreeResult result = await DownloadAsync(pair);
        Assert.Equal(
            [
                "2 files, 0 unchanged, 2 directories, 2 bytes, 6 problems",
                "Failed tree/broken (Failure)",
                "Failed tree/closed (PermissionDenied)",
                "Failed tree/file (IOException)",
                "Failed tree/folder (IOException)",
                "Failed tree/half (Failure)",
                "Failed tree/locked (PermissionDenied)",
            ],
            result.Lines()
        );
        Assert.Equal(["tree", "tree/file", "tree/folder", "tree/sub", "tree/sub/b", "tree/z"], _folder.Paths);
        await pair.SettleAsync();
    }

    [Fact(Timeout = 30_000)]
    public async Task A_file_that_changes_while_it_moves_arrives_and_is_reported()
    {
        _files.AddFiles("tree/a", "tree/log");
        bool hasChanged = false;
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request is { Type: SftpMessageType.Read, Path: "tree/log" } && !hasChanged)
                {
                    hasChanged = true;
                    _files.AddFile("tree/log", "22"u8);
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options);
        SftpTreeResult result = await DownloadAsync(pair);
        Assert.Equal(["2 files, 0 unchanged, 1 directories, 3 bytes, 1 problems", "SourceChanged tree/log"], result.Lines());
        Assert.Equal("22", _folder.Read("tree/log"));
    }

    [Fact(Timeout = 30_000)]
    public async Task A_file_whose_times_the_server_does_not_tell_arrives_and_is_reported()
    {
        _files.AddFiles("tree/a");
        var timeless = new SftpAttributes
        {
            Type = SftpFileType.File,
            Length = 1,
            Permissions = SftpTreeFace.Mode("644"),
        };
        var options = new SftpServerPeerOptions
        {
            Script = request =>
                request.Type == SftpMessageType.FStat
                    ? new SftpPeerAnswer(SftpPeerMessages.Attributes(request.Id, timeless))
                    : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options);
        SftpTreeResult result = await DownloadAsync(pair, new SftpTransferOptions { PreserveTimes = true });
        Assert.Equal(["1 files, 0 unchanged, 1 directories, 1 bytes, 1 problems", "AttributesRefused tree/a"], result.Lines());
        Assert.Equal("1", _folder.Read("tree/a"));
    }

    // A line for each would let a server fill the log.
    [Fact(Timeout = 30_000)]
    public async Task All_names_that_cannot_be_used_make_one_line_in_the_log()
    {
        _files.AddFiles("tree/a\nb", "tree/sub/c\u001B", "tree/sub/d", "tree/\u007F/e");
        var logger = new RecordingLogger();
        await using SftpPair pair = await SftpPair.OpenAsync(_files, settings: SftpFace.Settings(logger));
        SftpTreeResult result = await DownloadAsync(pair);
        Assert.Equal(
            [
                "1 files, 0 unchanged, 2 directories, 1 bytes, 3 problems",
                "NameRefused tree/a\nb",
                "NameRefused tree/sub/c\u001B",
                "NameRefused tree/\u007F",
            ],
            result.Lines()
        );
        Assert.Equal(["tree", "tree/sub", "tree/sub/d"], _folder.Paths);
        Assert.Equal(
            "Warning: Names that the SFTP server listed in \"tree\" cannot be used here and were passed over: 3, the first of"
                + " them \"a\\nb\".",
            Assert.Single(logger.Warnings())
        );
    }

    [Fact(Timeout = 30_000)]
    public async Task A_thousand_problems_are_kept_and_the_others_counted()
    {
        for (int i = 0; i < 1_200; i++)
        {
            _files.AddLink(string.Create(CultureInfo.InvariantCulture, $"tree/{i:D4}"), "nowhere");
        }

        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        SftpTreeResult result = await DownloadAsync(pair);
        Assert.Equal(1_200, result.ProblemCount);
        Assert.Equal(1_000, result.Problems.Count);
        Assert.Equal(new SftpTransferProblem("tree/0000", SftpProblemKind.LinkSkipped), result.Problems[0]);
    }

    [Theory(Timeout = 30_000)]
    [InlineData("missing", SftpError.NoSuchFile)]
    [InlineData("nowhere", SftpError.NoSuchFile)]
    [InlineData("file", SftpError.Failure)]
    [InlineData("closed", SftpError.PermissionDenied)]
    public async Task Without_its_root_there_is_no_tree(string path, SftpError reason)
    {
        _files.AddFiles("file");
        _files.AddLink("nowhere", "none");
        _files.AddDirectory("closed", UnixFileMode.None);
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        SftpException refused = await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.DownloadTreeAsync(path, _folder.Tree, cancellationToken: Token)
        );
        Assert.Equal(reason, refused.Reason);
        Assert.Equal(path, refused.Path);
        Assert.Empty(_folder.Paths);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_local_file_in_the_place_of_the_folder_fails_the_call()
    {
        _files.AddFiles("tree/a");
        _folder.Write("tree", "mine"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        await Assert.ThrowsAsync<IOException>(() => DownloadAsync(pair));
        Assert.Equal("mine", _folder.Read("tree"));
        Assert.Empty(pair.AskedFor("Open"));
    }

    // Forty-nine files were opened before, and with eight at a time no more than seven of them were still under way.
    [Fact(Timeout = 30_000)]
    public async Task The_end_of_the_connection_ends_the_tree_with_its_cause()
    {
        AddHundredFiles();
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
        Assert.Same(cause, await Assert.ThrowsAsync<RemoteConnectionException>(() => DownloadAsync(pair)));
        ExpectWholeFiles(42, 49);
    }

    // Whatever the client is at when that happens, the call throws the cause, no file is cut short, none that was there is
    // missing and nothing is left beside them.
    [Fact(Timeout = 60_000)]
    public async Task The_connection_may_end_at_any_request_and_every_file_is_whole()
    {
        _files.AddFiles("tree/a");
        _files.AddPattern("tree/sub/b", 300_000);
        string[] whole = _files.ContentsOf("tree");
        string[] allowed = [.. whole, SftpTreeFace.Line("a", "old"u8.ToArray())];
        int last = 0;
        bool isCut;
        do
        {
            last++;
            isCut = false;
            string folder = last.ToString(CultureInfo.InvariantCulture);
            _folder.Write($"{folder}/a", "old"u8);
            var cause = new RemoteConnectionException("The cable was cut.", isTransient: true);
            SftpServerPeer? peer = null;
            int count = 0;
            var options = new SftpServerPeerOptions
            {
                Script = request =>
                {
                    if (peer is not null && ++count == last)
                    {
                        isCut = true;
                        peer.End(cause);
                    }

                    return null;
                },
            };
            await using SftpPair pair = await SftpPair.OpenAsync(_files, options);
            peer = pair.Peer;
            Exception? thrown = await Record.ExceptionAsync(() =>
                pair.Client.DownloadTreeAsync("tree", _folder.PathOf(folder), cancellationToken: Token)
            );

            string[] here = _folder.ContentsOf(folder);
            Assert.Contains(here, static line => line.StartsWith("a ", StringComparison.Ordinal));
            Assert.Empty(here.Except(allowed, StringComparer.Ordinal));
            if (thrown is null)
            {
                Assert.Equal(whole, here);
            }
            else
            {
                Assert.Same(cause, thrown);
            }
        } while (isCut);

        // Two listings alone take six.
        Assert.InRange(last, 10, 100);
    }

    // No OPEN from the twentieth on gets an answer, so the call cannot come to its end by itself.
    [Fact(Timeout = 30_000)]
    public async Task A_cancelled_tree_leaves_whole_files_and_a_client_that_works()
    {
        AddHundredFiles();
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
            pair.Client.DownloadTreeAsync("tree", _folder.Tree, cancellationToken: cancelling.Token)
        );
        Assert.Equal(cancelling.Token, cancelled.CancellationToken);
        ExpectWholeFiles(12, 19);
        await pair.SettleAsync();
    }

    [Fact(Timeout = 30_000)]
    public async Task A_token_that_is_cancelled_already_asks_the_server_nothing()
    {
        _files.AddFiles("tree/a");
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            pair.Client.DownloadTreeAsync("tree", _folder.Tree, cancellationToken: new CancellationToken(canceled: true))
        );
        Assert.Empty(pair.Asked);
        Assert.Empty(_folder.Paths);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_client_that_was_disposed_downloads_nothing()
    {
        _files.AddFiles("tree/a");
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        await pair.Client.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => DownloadAsync(pair));
        Assert.Empty(_folder.Paths);
    }

    [Theory(Timeout = 30_000)]
    [InlineData(null, "folder", "remotePath")]
    [InlineData("", "folder", "remotePath")]
    [InlineData("a\0b", "folder", "remotePath")]
    [InlineData("a\uD83D", "folder", "remotePath")]
    [InlineData("tree", null, "localPath")]
    [InlineData("tree", "", "localPath")]
    public async Task A_path_that_is_none_is_refused_at_once(string? remotePath, string? localPath, string parameter)
    {
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        ArgumentException refused = Assert.ThrowsAny<ArgumentException>(() =>
        {
            _ = pair.Client.DownloadTreeAsync(remotePath!, localPath!, cancellationToken: Token);
        });
        Assert.Equal(parameter, refused.ParamName);
        Assert.Empty(pair.Asked);
    }

    [Theory(Timeout = 30_000)]
    [InlineData(true, 8, nameof(SftpTransferOptions.InPlace))]
    [InlineData(false, 0, nameof(SftpTransferOptions.MaxConcurrentFiles))]
    [InlineData(false, 65, nameof(SftpTransferOptions.MaxConcurrentFiles))]
    public async Task Options_that_no_download_can_have_are_refused_at_once(bool isInPlace, int files, string property)
    {
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        var options = new SftpTransferOptions { InPlace = isInPlace, MaxConcurrentFiles = files };
        ArgumentException refused = Assert.Throws<ArgumentException>(() =>
        {
            _ = DownloadAsync(pair, options);
        });
        Assert.StartsWith(property, refused.Message, StringComparison.Ordinal);
        Assert.Empty(pair.Asked);
    }

    // A server that answers a REALPATH in its own way.
    private static SftpServerPeerOptions RealPaths(
        Func<string, string> answer,
        SftpServerHabits habits = SftpServerHabits.None
    ) =>
        new()
        {
            Habits = habits,
            Script = request => request.Type == SftpMessageType.RealPath ? request.Names(answer(request.Path!)) : null,
        };

    private Task<SftpTreeResult> DownloadAsync(SftpPair pair, SftpTransferOptions? options = null) =>
        pair.Client.DownloadTreeAsync("tree", _folder.Tree, options, cancellationToken: Token);

    private void AddHundredFiles()
    {
        for (int i = 0; i < 100; i++)
        {
            _files.AddPattern(string.Create(CultureInfo.InvariantCulture, $"tree/{i:D2}"), 1_000 + i);
        }
    }

    // As many as that came to their end, each has the content of its source, and nothing is left of the others.
    private void ExpectWholeFiles(int least, int most)
    {
        string[] here = _folder.ContentsOf("tree");
        Assert.InRange(here.Length, least, most);
        Assert.Empty(here.Except(_files.ContentsOf("tree"), StringComparer.Ordinal));
    }
}
