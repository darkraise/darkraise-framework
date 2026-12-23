using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sftp;

// Copies of one file on the server, which does the work itself where it can.
internal sealed class SftpCopyTests
{
    private const int Piece = SftpTransferFace.Piece;

    // What one request copies.
    private const long Slice = 32 * 1024 * 1024;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory(Timeout = 30_000)]
    [InlineData(1, SftpExtensions.None)]
    [InlineData((3 * Piece) + 17, SftpExtensions.None)]
    [InlineData(0, SftpExtensions.CopyData)]
    [InlineData(1, SftpExtensions.CopyData)]
    [InlineData(Piece, SftpExtensions.CopyData)]
    [InlineData((9 * Piece) + 17, SftpExtensions.CopyData)]
    [InlineData((9 * Piece) + 17, SftpExtensions.CopyData | SftpExtensions.Limits)]
    public async Task A_copy_has_every_byte_and_leaves_nothing_beside_it(int length, SftpExtensions missing)
    {
        var files = new SftpPeerFiles();
        files.AddPattern("old", length);
        await using SftpPair pair = await SftpPair.OpenAsync(files, SftpFace.Without(missing));
        SftpTransferResult result = await pair.Client.CopyFileAsync("old", "target", cancellationToken: Token);
        Assert.Equal(new SftpTransferResult { Length = length }, result);
        Assert.Equal(SftpTransferFace.Pattern(length), files.Read("target"));
        Assert.Equal(["/home/user/old", "/home/user/target"], files.Paths);
        await pair.SettleAsync();
    }

    // The source is closed before the target takes its name, for that may be the name of the source.
    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_server_copies_beside_the_target_and_then_the_name_changes(bool overwrites)
    {
        string[] naming = overwrites ? ["posix-rename target.*.part target"] : ["LStat target", "Rename target.*.part target"];
        var files = new SftpPeerFiles();
        files.AddFile("old", "content"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        await pair.Client.CopyFileAsync("old", "target", overwrites, cancellationToken: Token);
        Assert.Equal(
            [
                "LStat target",
                "Stat old",
                "Open old",
                "FStat old",
                "Open target.*.part",
                "FStat target.*.part",
                "copy-data old",
                "FStat old",
                "Close old",
                "Close target.*.part",
                "Stat target.*.part",
                .. naming,
            ],
            pair.Story()
        );
        Assert.Equal("content"u8, files.Read("target"));
    }

    // A server serves nobody else while it copies, so it gets a part of a large file at a time, each when it has done the one
    // before. None starts at the end or behind it: some servers say of such a request that it has worked, as often as they are
    // asked. The server of this test copies nothing.
    [Theory(Timeout = 30_000)]
    [InlineData(1L, "0+1")]
    [InlineData(Slice - 1, "0+33554431")]
    [InlineData(Slice, "0+33554432")]
    [InlineData(Slice + 1, "0+33554432 33554432+1")]
    [InlineData((3 * Slice) + 5, "0+33554432 33554432+33554432 67108864+33554432 100663296+5")]
    public async Task A_large_file_is_copied_slice_by_slice(long length, string slices)
    {
        var files = new SftpPeerFiles();
        files.AddPattern("old", length);
        int open = 0;
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Extension == "copy-data")
                {
                    Assert.Equal(1, Interlocked.Increment(ref open));
                    return new SftpPeerAnswer(SftpPeerMessages.Status(request.Id, SftpError.None)) { After = DoneAsync() };
                }

                bool measures = request is { Type: SftpMessageType.Stat, Path: not "old" };
                return measures ? request.Show(new SftpAttributes { Length = length }) : null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpTransferResult result = await pair.Client.CopyFileAsync("old", "target", cancellationToken: Token);
        Assert.Equal(new SftpTransferResult { Length = length }, result);
        SftpPeerRequest[] copies =
        [
            .. pair.Sent(SftpMessageType.Extended).Where(static request => request.Extension == "copy-data"),
        ];
        Assert.Equal(slices, string.Join(' ', copies.Select(static copy => $"{copy.Offset}+{copy.CopyLength}")));
        Assert.All(copies, static copy => Assert.Equal(copy.Offset, copy.TargetOffset));

        async Task DoneAsync()
        {
            await Task.Yield();
            Interlocked.Decrement(ref open);
        }
    }

    // As the files of /proc, and those of a server that tells no lengths. A length of 0 in the request is all there is.
    [Theory(Timeout = 30_000)]
    [InlineData(null)]
    [InlineData(0L)]
    public async Task A_file_without_a_length_is_copied_in_one_request(long? told)
    {
        var files = new SftpPeerFiles();
        files.AddPattern("old", Piece + 1);
        var options = new SftpServerPeerOptions
        {
            Script = request => request.Path == "old" && IsQuestion(request) ? request.Show(Told()) : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpTransferResult result = await pair.Client.CopyFileAsync("old", "target", cancellationToken: Token);
        Assert.Equal(new SftpTransferResult { Length = Piece + 1 }, result);
        Assert.Equal(SftpTransferFace.Pattern(Piece + 1), files.Read("target"));
        SftpPeerRequest copy = Assert.Single(
            pair.Sent(SftpMessageType.Extended),
            static request => request.Extension == "copy-data"
        );
        Assert.Equal((0L, 0UL), (copy.Offset, copy.CopyLength));

        SftpAttributes Told() => files.Find("old")! with { Length = told };
    }

    // Nobody could say then whether all of it has arrived.
    [Fact(Timeout = 30_000)]
    public async Task A_copy_of_which_nobody_knows_the_length_is_refused()
    {
        var files = new SftpPeerFiles();
        files.AddFile("old", "content"u8);
        files.AddFile("target", "old"u8);
        var options = new SftpServerPeerOptions
        {
            Script = static request => IsQuestion(request) ? request.Show(new SftpAttributes { Type = SftpFileType.File }) : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpException refused = await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.CopyFileAsync("old", "target", overwrite: true, cancellationToken: Token)
        );
        Assert.Equal("\"target\" was copied, and the server does not say how long it is.", refused.Message);
        await pair.SettleAsync(() => files.Paths.Count == 2);
        Assert.Equal("old"u8, files.Read("target"));
    }

    // Shorter by the time the server reads it. OpenSSH says that it met the end, but not when that lies in the last 64 KiB of what
    // it was asked for, and other servers never do.
    [Theory(Timeout = 30_000)]
    [InlineData(60_000, SftpServerHabits.None)]
    [InlineData(80_000, SftpServerHabits.None)]
    [InlineData(60_000, SftpServerHabits.CopyDataNeverEnds)]
    public async Task A_source_that_shrinks_is_copied_up_to_its_end_and_says_so(int left, SftpServerHabits habits)
    {
        var files = new SftpPeerFiles();
        files.AddPattern("old", 100_000);
        files.AddFile("target", "old"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(files, ChangingAtTheCopy(files, left, habits));
        SftpTransferResult result = await pair.Client.CopyFileAsync("old", "target", overwrite: true, cancellationToken: Token);
        Assert.Equal(new SftpTransferResult { Length = left, SourceChanged = true }, result);
        Assert.Equal(SftpTransferFace.Pattern(left), files.Read("target"));
    }

    // The source is what it was, so what has arrived is no copy of it.
    [Fact(Timeout = 30_000)]
    public async Task A_server_that_only_says_that_it_has_copied_costs_nobody_the_old_file()
    {
        var files = new SftpPeerFiles();
        files.AddPattern("old", 100_000);
        files.AddFile("target", "old"u8);
        var options = new SftpServerPeerOptions
        {
            Script = static request =>
                request.Extension == "copy-data" ? new SftpPeerAnswer(SftpPeerMessages.Status(request.Id, SftpError.None)) : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpException refused = await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.CopyFileAsync("old", "target", overwrite: true, cancellationToken: Token)
        );
        Assert.Equal("\"target\" has 0 bytes on the server and not the 100000 that it should have.", refused.Message);
        await pair.SettleAsync(() => files.Paths.Count == 2);
        Assert.Equal("old"u8, files.Read("target"));
    }

    [Fact(Timeout = 30_000)]
    public async Task A_source_that_grows_is_copied_as_long_as_it_was_and_says_so()
    {
        var files = new SftpPeerFiles();
        files.AddPattern("old", 60_000);
        await using SftpPair pair = await SftpPair.OpenAsync(files, ChangingAtTheCopy(files, 100_000));
        SftpTransferResult result = await pair.Client.CopyFileAsync("old", "target", cancellationToken: Token);
        Assert.Equal(new SftpTransferResult { Length = 60_000, SourceChanged = true }, result);
        Assert.Equal(SftpTransferFace.Pattern(60_000), files.Read("target"));
    }

    // A server that announces the extension and does not know it is one without it.
    [Fact(Timeout = 30_000)]
    public async Task A_refused_extension_costs_no_copy()
    {
        var files = new SftpPeerFiles();
        files.AddPattern("old", Piece + 1);
        var options = new SftpServerPeerOptions
        {
            Script = static request => request.Extension == "copy-data" ? request.Refuse(SftpError.OperationUnsupported) : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpTransferResult result = await pair.Client.CopyFileAsync("old", "target", cancellationToken: Token);
        Assert.Equal(new SftpTransferResult { Length = Piece + 1 }, result);
        Assert.Equal(SftpTransferFace.Pattern(Piece + 1), files.Read("target"));
        Assert.Single(pair.Asked, static request => request == "copy-data old");
    }

    // What the server has copied by then is there. The first slice of this one is only said to be.
    [Fact(Timeout = 30_000)]
    public async Task An_extension_that_is_refused_later_leaves_the_rest_to_the_client()
    {
        var files = new SftpPeerFiles();
        files.AddPattern("old", Slice + Piece + 1);
        var options = new SftpServerPeerOptions
        {
            KeepsNothing = true,
            Script = static request =>
                request.Extension != "copy-data" ? null
                : request.Offset == 0 ? new SftpPeerAnswer(SftpPeerMessages.Status(request.Id, SftpError.None))
                : request.Refuse(SftpError.OperationUnsupported),
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpTransferResult result = await pair.Client.CopyFileAsync("old", "target", cancellationToken: Token);
        Assert.Equal(new SftpTransferResult { Length = Slice + Piece + 1 }, result);
        Assert.Equal(
            [$"{Slice}+{Piece}", $"{Slice + Piece}+1"],
            pair.Sent(SftpMessageType.Write).Select(static write => $"{write.Offset}+{write.Length}")
        );
        Assert.Equal(Slice, pair.Sent(SftpMessageType.Read).Min(static read => read.Offset));
    }

    // What was read holds its room until it was sent on, so there is one window for each way and no more. This server lets the
    // client ask for all that it wants before it answers.
    [Fact(Timeout = 30_000)]
    public async Task Through_the_client_goes_no_more_than_two_windows_hold()
    {
        const int Window = 1024 * 1024;
        var files = new SftpPeerFiles();
        files.AddPattern("old", 5 * Window);
        SftpServerPeerOptions options = new()
        {
            Extensions = SftpFace.AllExtensions & ~SftpExtensions.CopyData,
            Habits = SftpServerHabits.AnswersOvertake,
            KeepsNothing = true,
        };
        SftpSessionSettings settings = SftpFace.Settings(limits: RemoteLimits.Default with { MaxTransferWindow = Window });
        await using SftpPair pair = await SftpPair.OpenAsync(files, options, settings);
        SftpTransferResult result = await pair.Client.CopyFileAsync("old", "target", cancellationToken: Token);
        Assert.Equal(new SftpTransferResult { Length = 5 * Window }, result);
        Assert.InRange(pair.Peer.MostInFlight, Window / 2, 2 * Window);
    }

    // A server may say that it reads more in one request than it writes.
    [Fact(Timeout = 30_000)]
    public async Task Through_the_client_no_write_is_longer_than_the_server_takes()
    {
        const int Most = 40_000;
        var files = new SftpPeerFiles();
        files.AddPattern("old", Piece + 1);
        SftpServerPeerOptions options = SftpFace.Without(
            SftpExtensions.CopyData,
            script: static request =>
                request.Extension == "limits@openssh.com" ? request.Limited(256 * 1024, Piece, Most, 100) : null
        );
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        await pair.Client.CopyFileAsync("old", "target", cancellationToken: Token);
        Assert.Equal(SftpTransferFace.Pattern(Piece + 1), files.Read("target"));
        Assert.Equal(Piece, pair.Sent(SftpMessageType.Read).Max(static read => read.Length));
        Assert.Equal(Most, pair.Sent(SftpMessageType.Write).Max(static write => write.Length));
    }

    [Theory(Timeout = 30_000)]
    [InlineData("target")]
    [InlineData("nowhere")]
    public async Task Without_overwrite_what_is_there_stays(string newPath)
    {
        var files = new SftpPeerFiles();
        files.AddFile("old", "content"u8);
        files.AddFile("target", "old"u8);
        files.AddLink("nowhere", "missing");
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        SftpException taken = await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.CopyFileAsync("old", newPath, cancellationToken: Token)
        );
        Assert.Equal((SftpError.FileAlreadyExists, newPath), (taken.Reason, taken.Path));
        Assert.Equal([$"LStat {newPath}"], pair.Asked);
        Assert.Equal("old"u8, files.Read("target"));
        Assert.Equal(["/home/user/nowhere", "/home/user/old", "/home/user/target"], files.Paths);
    }

    // Both names are one file, by another spelling, through a link and as a second name of its own. The copy is made of what is
    // still there, and nothing is lost.
    [Theory(Timeout = 30_000)]
    [InlineData("./old", true)]
    [InlineData("link", true)]
    [InlineData("twin", true)]
    [InlineData("./old", false)]
    public async Task A_file_that_is_copied_onto_itself_keeps_its_content(string newPath, bool hasExtension)
    {
        var files = new SftpPeerFiles();
        files.AddFile("old", "content"u8);
        files.AddLink("link", "old");
        await using SftpPair pair = await SftpPair.OpenAsync(
            files,
            SftpFace.Without(hasExtension ? SftpExtensions.None : SftpExtensions.CopyData)
        );
        await pair.Client.CreateHardLinkAsync("twin", "old", Token);
        SftpTransferResult result = await pair.Client.CopyFileAsync("old", newPath, overwrite: true, cancellationToken: Token);
        Assert.Equal(new SftpTransferResult { Length = 7 }, result);
        Assert.Equal(["/home/user/link", "/home/user/old", "/home/user/twin"], files.Paths);
        Assert.Equal(SftpFileType.SymbolicLink, files.Find("link")?.Type);
        Assert.Equal("content"u8, files.Read("old"));
        Assert.Equal("content"u8, files.Read("twin"));
    }

    // A directory on either side, by its path, by its name and through a link. Nothing here can be done in place, so no message
    // speaks of that.
    [Theory(Timeout = 30_000)]
    [InlineData("folder", "target", "\"folder\" is a directory.")]
    [InlineData("old", "folder", "\"folder\" is a directory, and a file needs a path of its own.")]
    [InlineData("old", "to folder", "\"to folder\" is a directory, and a file needs a path of its own.")]
    [InlineData("old", "folder/", "\"folder/\" is the path of a directory, and a file needs one of its own.")]
    [InlineData("old", "pipe", "\"pipe\" is no regular file, and a file would take its place.")]
    [InlineData("old", "link", "\"link\" is a link, and the server does not say what it leads to.")]
    public async Task What_cannot_be_copied_is_refused_and_nothing_changes(string path, string newPath, string message)
    {
        var files = new SftpPeerFiles();
        files.AddFile("old", "content"u8);
        files.AddFile("pipe", ""u8);
        files.AddDirectory("folder");
        files.AddLink("link", "old");
        files.AddLink("to folder", "folder");
        var options = new SftpServerPeerOptions
        {
            Script = static request =>
                request.Path == "pipe" ? request.Show(new SftpAttributes { Type = SftpFileType.Other })
                : request is { Type: SftpMessageType.RealPath, Path: "link" } ? request.Names("/home/user/link")
                : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        IReadOnlyList<string> before = files.Paths;
        SftpException refused = await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.CopyFileAsync(path, newPath, overwrite: true, cancellationToken: Token)
        );
        Assert.Equal((SftpError.Failure, message), (refused.Reason, refused.Message));
        await pair.SettleAsync();
        Assert.Equal(before, files.Paths);
        Assert.Equal("content"u8, files.Read("old"));
    }

    // The way without a second file is one of uploads alone.
    [Theory(Timeout = 30_000)]
    [InlineData(SftpMessageType.Open)]
    [InlineData(SftpMessageType.Extended)]
    public async Task A_refusal_speaks_of_nothing_that_a_copy_cannot_do(SftpMessageType refused)
    {
        var files = new SftpPeerFiles();
        files.AddFile("old", "content"u8);
        files.AddFile("target", "old"u8);
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                bool isIt = request.Type == refused && (request.NewPath == "target" || request.Path != "old");
                return isIt && !SftpFace.IsOpening(request) ? request.Refuse(SftpError.PermissionDenied) : null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpException thrown = await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.CopyFileAsync("old", "target", overwrite: true, cancellationToken: Token)
        );
        Assert.Equal(SftpError.PermissionDenied, thrown.Reason);
        Assert.DoesNotContain("InPlace", thrown.Message, StringComparison.Ordinal);
        Assert.Equal("old"u8, files.Read("target"));
        if (refused == SftpMessageType.Extended)
        {
            // It was the last step.
            string kept = Assert.Single(files.Partials());
            Assert.Equal("content"u8, files.Read(kept));
            Assert.Contains("kept as \"target.*.part\".", SftpTransferFace.Mask(thrown.Message), StringComparison.Ordinal);
        }
    }

    // A refused slice, and one that the server has no more room for.
    [Fact(Timeout = 30_000)]
    public async Task A_refusal_while_it_copies_leaves_the_old_file_alone()
    {
        var files = new SftpPeerFiles();
        files.AddFile("old", "content"u8);
        files.AddFile("target", "old"u8);
        var options = new SftpServerPeerOptions
        {
            Script = static request =>
                request.Extension == "copy-data" ? request.Refuse(SftpError.Failure, "No space left on device") : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpException thrown = await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.CopyFileAsync("old", "target", overwrite: true, cancellationToken: Token)
        );
        Assert.Equal((SftpError.Failure, "No space left on device"), (thrown.Reason, thrown.ServerMessage));
        Assert.StartsWith("The server refused to copy \"old\"", thrown.Message, StringComparison.Ordinal);
        await pair.SettleAsync(() => files.Paths.Count == 2);
        Assert.Equal("old"u8, files.Read("target"));
    }

    // A new file has the source's bits as far as the server's umask, 0022 here, leaves them, and one that is replaced keeps its
    // own. Set-user-id and its kind never travel. The time is that of the copy.
    [Theory(Timeout = 30_000)]
    [InlineData("640", "", "640")]
    [InlineData("666", "", "644")]
    [InlineData("444", "", "444")]
    [InlineData("4755", "", "755")]
    [InlineData("644", "600", "600")]
    [InlineData("600", "644", "644")]
    public async Task A_copy_has_the_permissions_of_its_source_or_of_what_it_replaces(
        string source,
        string replaced,
        string finished
    )
    {
        var files = new SftpPeerFiles();
        files.AddFile("old", "content"u8, SftpTransferFace.Mode(source), SftpTransferFace.Time);
        if (replaced.Length > 0)
        {
            files.AddFile("target", "old"u8, SftpTransferFace.Mode(replaced));
        }

        UnixFileMode most = SftpTransferFace.Mode(finished) | SftpTransferFace.Mode("600");
        List<UnixFileMode> tooOpen = [];
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Extension == "copy-data")
                {
                    UnixFileMode present = files.Find(Assert.Single(files.Partials()))!.Permissions!.Value;
                    tooOpen.Add(present & ~most);
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpTransferResult result = await pair.Client.CopyFileAsync("old", "target", overwrite: true, cancellationToken: Token);
        Assert.Equal(new SftpTransferResult { Length = 7 }, result);
        SftpAttributes copy = files.Find("target")!;
        Assert.Equal(SftpTransferFace.Mode(finished), copy.Permissions);
        Assert.NotEqual(SftpTransferFace.Time, copy.LastWriteTime!.Value);
        Assert.Equal([UnixFileMode.None], tooOpen);
    }

    // The source is there whatever happens, and of the target what is said at ExpectBoth. The server does the copy itself in
    // twelve requests, and through the client a file of two pieces takes sixteen.
    [Theory(Timeout = 60_000)]
    [InlineData(true, false, 12)]
    [InlineData(true, true, 12)]
    [InlineData(false, false, 16)]
    [InlineData(false, true, 16)]
    public async Task Wherever_the_line_goes_dead_nothing_is_lost(bool hasExtension, bool isDone, int requests)
    {
        byte[] content = SftpTransferFace.Pattern(Piece + 1);
        int cuts = 0;
        while (true)
        {
            SftpPeerFiles files = BothFiles();
            Func<SftpPeerRequest, SftpPeerAnswer?> script = SftpTransferFace.CutAt(cuts + 1, isDone, SftpTransferFace.Die);
            await using SftpPair pair = await SftpPair.OpenAsync(files, Options(hasExtension, script));
            Exception? ended = await Record.ExceptionAsync(() =>
                pair.Client.CopyFileAsync("old", "target", overwrite: true, cancellationToken: Token)
            );
            Assert.Equal(content, files.Read("old"));
            if (ended is null)
            {
                Assert.Equal(content, files.Read("target"));
                Assert.Equal(["/home/user/old", "/home/user/target"], files.Paths);
                break;
            }

            Assert.IsAssignableFrom<RemoteException>(ended);
            files.ExpectBoth(content, ended);
            cuts++;
        }

        Assert.Equal(requests, cuts);
    }

    [Theory(Timeout = 60_000)]
    [InlineData(true, 12)]
    [InlineData(false, 16)]
    public async Task Wherever_it_is_cancelled_one_whole_file_is_there(bool hasExtension, int requests)
    {
        byte[] content = SftpTransferFace.Pattern(Piece + 1);
        int cancelled = 0;
        for (int number = 1; number <= requests; number++)
        {
            SftpPeerFiles files = BothFiles();
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
            Func<SftpPeerRequest, SftpPeerAnswer?> script = SftpTransferFace.CutAt(number, isDone: false, cancel.Cancel);
            await using SftpPair pair = await SftpPair.OpenAsync(files, Options(hasExtension, script));
            Exception? ended = await Record.ExceptionAsync(() =>
                pair.Client.CopyFileAsync("old", "target", overwrite: true, cancellationToken: cancel.Token)
            );
            await pair.SettleAsync(() => files.Paths.Count == 2);
            Assert.Equal(content, files.Read("old"));
            if (ended is null)
            {
                Assert.Equal(content, files.Read("target"));
                continue;
            }

            Assert.IsAssignableFrom<OperationCanceledException>(ended);
            files.ExpectBoth(content, ended);
            cancelled++;
        }

        // The last request gives the name. What was cancelled by then has not come so far.
        Assert.InRange(cancelled, requests - 1, requests);
    }

    [Fact(Timeout = 30_000)]
    public async Task What_cannot_work_is_refused_before_anything_is_asked()
    {
        await using SftpPair pair = await SftpPair.OpenAsync(new SftpPeerFiles());
        SftpClient client = pair.Client;
        Assert.Equal("path", Refused(() => client.CopyFileAsync(null!, "target")).ParamName);
        Assert.Equal("path", Refused(() => client.CopyFileAsync("", "target")).ParamName);
        Assert.Equal("newPath", Refused(() => client.CopyFileAsync("old", null!)).ParamName);
        Assert.Equal("newPath", Refused(() => client.CopyFileAsync("old", "a\0b")).ParamName);
        Assert.Empty(pair.Asked);

        // It comes from the call itself, and not from its task.
        static ArgumentException Refused(Func<Task> call) =>
            Assert.ThrowsAny<ArgumentException>(() =>
            {
                _ = call();
            });
    }

    private static bool IsQuestion(SftpPeerRequest request) => request.Type is SftpMessageType.Stat or SftpMessageType.FStat;

    private static SftpPeerFiles BothFiles()
    {
        var files = new SftpPeerFiles();
        files.AddPattern("old", Piece + 1);
        files.AddFile("target", "old"u8);
        return files;
    }

    private static SftpServerPeerOptions Options(bool hasExtension, Func<SftpPeerRequest, SftpPeerAnswer?> script) =>
        SftpFace.Without(hasExtension ? SftpExtensions.None : SftpExtensions.CopyData, script: script);

    // "old" has another length by the time the server begins to copy it.
    private static SftpServerPeerOptions ChangingAtTheCopy(
        SftpPeerFiles files,
        int length,
        SftpServerHabits habits = SftpServerHabits.None
    ) =>
        new()
        {
            Habits = habits,
            Script = request =>
            {
                if (request.Extension == "copy-data")
                {
                    files.AddFile("old", SftpTransferFace.Pattern(length));
                }

                return null;
            },
        };
}
