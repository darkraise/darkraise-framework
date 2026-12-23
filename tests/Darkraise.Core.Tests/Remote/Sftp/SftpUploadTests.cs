using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sftp;

// Uploads of one file from a file of this machine or from a stream. SftpUploadTargetTests has what they do about the name, the
// permissions and what is there already, SftpUploadCutTests what is left where one does not come to its end.
internal sealed class SftpUploadTests
{
    private const int Piece = SftpTransferFace.Piece;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory(Timeout = 30_000)]
    [InlineData(0, SftpServerHabits.None)]
    [InlineData(1, SftpServerHabits.None)]
    [InlineData(Piece - 1, SftpServerHabits.None)]
    [InlineData(Piece, SftpServerHabits.None)]
    [InlineData(Piece + 1, SftpServerHabits.None)]
    [InlineData((9 * Piece) + 17, SftpServerHabits.WritesInParallel)]
    [InlineData((9 * Piece) + 17, SftpServerHabits.AnswersOvertake)]
    [InlineData((9 * Piece) + 17, SftpServerHabits.NoPermissions)]
    public async Task An_upload_has_every_byte_and_leaves_nothing_beside_it(int length, SftpServerHabits habits)
    {
        using var folder = new SftpTransferFolder();
        byte[] content = SftpTransferFace.Pattern(length);
        string source = folder.Write("source", content);
        var files = new SftpPeerFiles();
        await using SftpPair pair = await SftpPair.OpenAsync(files, new SftpServerPeerOptions { Habits = habits });
        using var stream = new SftpPatternStream(length);
        SftpTransferResult first = await pair.Client.UploadFileAsync(source, "first", cancellationToken: Token);
        SftpTransferResult second = await pair.Client.UploadFileAsync(stream, "second", cancellationToken: Token);
        var whole = new SftpTransferResult { Length = length };
        Assert.Equal((whole, whole), (first, second));
        Assert.Equal(content, files.Read("first"));
        Assert.Equal(content, files.Read("second"));
        Assert.Equal(["/home/user/first", "/home/user/second"], files.Paths);
        await pair.SettleAsync();
    }

    // What is under way when the last byte has left, a server may do in any order. So nothing goes behind the WRITEs until all of
    // them were answered. Then all that is left goes out together but for the name, which waits for every answer.
    [Fact(Timeout = 30_000)]
    public async Task What_ends_an_upload_goes_out_together_behind_the_answers_to_all_writes()
    {
        using var folder = new SftpTransferFolder();
        string source = folder.Write("source", SftpTransferFace.Pattern(Piece + 1));
        File.SetLastWriteTimeUtc(source, SftpTransferFace.Time.UtcDateTime);
        var files = new SftpPeerFiles();
        files.AddFile("target", "old"u8);
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request is not { Type: SftpMessageType.Write, Offset: Piece })
                {
                    return null;
                }

                arrived.SetResult();
                return PipelineRig.Held(request, gate.Task);
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        var all = new SftpTransferOptions { PreserveTimes = true, FlushToDisk = true };
        Task<SftpTransferResult> upload = pair.Client.UploadFileAsync(source, "target", all, cancellationToken: Token);
        await arrived.Task.WaitAsync(Token);
        for (int i = 0; i < 20; i++)
        {
            await pair.Client.GetRealPathAsync(".", Token);
        }

        string[] before = pair.Story();
        gate.SetResult();
        SftpTransferResult result = await upload;
        Assert.Equal(new SftpTransferResult { Length = Piece + 1, FlushedToDisk = true }, result);
        string[] writes = ["LStat target", "Open target.*.part", "FStat target.*.part", .. Twice("Write target.*.part")];
        Assert.Equal(writes, before);
        Assert.Equal(
            [
                .. writes,
                "FSetStat target.*.part",
                "fsync target.*.part",
                "Close target.*.part",
                "Stat target.*.part",
                "posix-rename target.*.part target",
            ],
            pair.Story()
        );
        Assert.Equal(SftpTransferFace.Time, files.Find("target")!.LastWriteTime);

        static string[] Twice(string request) => [request, request];
    }

    // The server gives each byte that it writes a time of its own, and runs the WRITEs last of all that waits.
    [Fact(Timeout = 30_000)]
    public async Task Times_and_length_are_right_on_a_server_that_does_not_keep_the_order()
    {
        const int Length = (9 * Piece) + 1;
        using var folder = new SftpTransferFolder();
        string source = folder.Write("source", SftpTransferFace.Pattern(Length));
        File.SetLastWriteTimeUtc(source, SftpTransferFace.Time.UtcDateTime);
        var files = new SftpPeerFiles();
        await using SftpPair pair = await SftpPair.OpenAsync(
            files,
            new SftpServerPeerOptions { Habits = SftpServerHabits.WritesInParallel }
        );
        SftpTransferResult result = await pair.Client.UploadFileAsync(
            source,
            "target",
            new SftpTransferOptions { PreserveTimes = true },
            cancellationToken: Token
        );
        Assert.Equal(new SftpTransferResult { Length = Length }, result);
        Assert.Equal(SftpTransferFace.Time, files.Find("target")!.LastWriteTime);
        Assert.Equal(SftpTransferFace.Pattern(Length), files.Read("target"));
    }

    [Fact(Timeout = 30_000)]
    public async Task Without_PreserveTimes_the_time_is_that_of_the_upload()
    {
        using var folder = new SftpTransferFolder();
        string source = folder.Write("source", "new"u8);
        File.SetLastWriteTimeUtc(source, SftpTransferFace.Time.UtcDateTime);
        var files = new SftpPeerFiles();
        var clock = new ManualClock();
        await using SftpPair pair = await SftpPair.OpenAsync(files, new SftpServerPeerOptions { Time = clock });
        await pair.Client.UploadFileAsync(source, "target", cancellationToken: Token);
        Assert.Equal(clock.GetUtcNow(), files.Find("target")!.LastWriteTime);
    }

    // A disk that has filled up without a word, for example. The bytes that are there are not the file.
    [Fact(Timeout = 30_000)]
    public async Task A_file_that_has_another_length_in_the_end_never_gets_the_name()
    {
        var files = new SftpPeerFiles();
        files.AddFile("target", "old"u8);
        var options = new SftpServerPeerOptions
        {
            Script = static request =>
                request.Type == SftpMessageType.Stat ? request.Show(new SftpAttributes { Length = 299 }) : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        using var source = new SftpPatternStream(300);
        SftpException wrong = await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.UploadFileAsync(source, "target", cancellationToken: Token)
        );
        Assert.Equal(SftpError.Failure, wrong.Reason);
        Assert.Equal("\"target\" has 299 bytes on the server and not the 300 that it should have.", wrong.Message);
        await ExpectOnlyOldAsync(pair, files);
    }

    // Every WRITE was acknowledged, so a server that does not say how long the file is costs nobody the upload.
    [Theory(Timeout = 30_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_length_that_the_server_does_not_tell_is_no_wrong_one(bool isRefused)
    {
        var files = new SftpPeerFiles();
        var options = new SftpServerPeerOptions
        {
            Script = request =>
                request.Type != SftpMessageType.Stat ? null
                : isRefused ? request.Refuse(SftpError.PermissionDenied)
                : request.Show(new SftpAttributes { Type = SftpFileType.File }),
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        using var source = new SftpPatternStream(300);
        Assert.Equal(300, (await pair.Client.UploadFileAsync(source, "target", cancellationToken: Token)).Length);
        Assert.Equal(SftpTransferFace.Pattern(300), files.Read("target"));
    }

    // A refused WRITE, a disk that fails in the end, and a server that finds out only when the file is closed. In each case the
    // server's own words come out, the old file stays, and what was sent goes.
    [Theory(Timeout = 30_000)]
    [InlineData(SftpMessageType.Write, "The server refused to write to \"target.*.part\"")]
    [InlineData(SftpMessageType.Extended, "The server refused to flush to its disk \"target.*.part\"")]
    [InlineData(SftpMessageType.Close, "The server refused to close \"target.*.part\"")]
    public async Task A_refusal_on_the_way_leaves_the_old_file_alone(SftpMessageType refused, string message)
    {
        var files = new SftpPeerFiles();
        files.AddFile("target", "old"u8);
        int count = 0;
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                // The second WRITE of three. A CLOSE closes the handle whatever its answer is.
                bool isIt =
                    !SftpFace.IsOpening(request)
                    && request.Type == refused
                    && ++count == (refused == SftpMessageType.Write ? 2 : 1);
                if (isIt && refused == SftpMessageType.Close)
                {
                    request.Serve();
                }

                return isIt ? request.Refuse(SftpError.Failure, "No space left on device") : null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        using var source = new SftpPatternStream((2 * Piece) + 1);
        SftpException thrown = await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.UploadFileAsync(
                source,
                "target",
                new SftpTransferOptions { FlushToDisk = true },
                cancellationToken: Token
            )
        );
        Assert.Equal((SftpError.Failure, "No space left on device"), (thrown.Reason, thrown.ServerMessage));
        Assert.StartsWith(message, SftpTransferFace.Mask(thrown.Message), StringComparison.Ordinal);
        await ExpectOnlyOldAsync(pair, files);
    }

    // It is not there, or it is announced and yet not there.
    [Theory(Timeout = 30_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_server_that_cannot_flush_is_no_failure(bool isAnnounced)
    {
        var files = new SftpPeerFiles();
        SftpServerPeerOptions options = SftpFace.Without(
            isAnnounced ? SftpExtensions.None : SftpExtensions.FSync,
            script: static request =>
                request.Extension == "fsync@openssh.com" ? request.Refuse(SftpError.OperationUnsupported) : null
        );
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        using var source = new SftpPatternStream(3);
        SftpTransferResult result = await pair.Client.UploadFileAsync(
            source,
            "target",
            new SftpTransferOptions { FlushToDisk = true },
            cancellationToken: Token
        );
        Assert.Equal(new SftpTransferResult { Length = 3 }, result);
        Assert.Equal(isAnnounced, pair.Story().Contains("fsync target.*.part", StringComparer.Ordinal));
    }

    [Fact(Timeout = 30_000)]
    public async Task Refused_times_and_permissions_cost_no_byte()
    {
        using var folder = new SftpTransferFolder();
        string source = folder.Write("source", "new"u8);
        var files = new SftpPeerFiles();
        files.AddFile("target", "old"u8);
        var options = new SftpServerPeerOptions
        {
            Script = static request =>
                request.Type == SftpMessageType.FSetStat ? request.Refuse(SftpError.PermissionDenied) : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpTransferResult result = await pair.Client.UploadFileAsync(
            source,
            "target",
            new SftpTransferOptions { PreserveTimes = true },
            cancellationToken: Token
        );
        Assert.Equal(new SftpTransferResult { Length = 3, AttributesRefused = true }, result);
        Assert.Equal("new"u8, files.Read("target"));
    }

    // The program that writes a log has it open. Windows lists such a file with the length that it had when it was last closed.
    [Fact(Timeout = 30_000)]
    public async Task A_log_that_is_being_written_arrives_up_to_its_end_and_says_so()
    {
        using var folder = new SftpTransferFolder();
        byte[] content = SftpTransferFace.Pattern(3 * Piece);
        var sharing = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.ReadWrite | FileShare.Delete,
            BufferSize = 0,
        };
        using var log = new FileStream(folder.At("log"), sharing);
        log.Write(content.AsSpan(0, Piece + 1_000));
        var files = new SftpPeerFiles();
        bool hasGrown = false;
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type == SftpMessageType.Write && !hasGrown)
                {
                    hasGrown = true;
                    log.Write(content.AsSpan(Piece + 1_000));
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpTransferResult result = await pair.Client.UploadFileAsync(folder.At("log"), "log", cancellationToken: Token);
        Assert.True(result.SourceChanged);
        int length = (int)result.Length;
        Assert.InRange(length, Piece + 1_000, 3 * Piece);
        Assert.Equal(content[..length], files.Read("log"));

        // Nobody writes any more.
        result = await pair.Client.UploadFileAsync(folder.At("log"), "log", cancellationToken: Token);
        Assert.Equal(new SftpTransferResult { Length = 3 * Piece }, result);
        Assert.Equal(content, files.Read("log"));
    }

    // A pipe says so too, and opening one would hold up a thread for good. This one would never end.
    [Fact(Timeout = 30_000)]
    public async Task What_has_no_length_on_Unix_is_not_opened()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no devices among its files.");
        var files = new SftpPeerFiles();
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        SftpTransferResult result = await pair.Client.UploadFileAsync("/dev/zero", "target", cancellationToken: Token);
        Assert.Equal(0, result.Length);
        Assert.Empty(files.Read("target"));
    }

    [Fact(Timeout = 30_000)]
    public async Task A_source_that_cannot_be_read_costs_no_request()
    {
        using var folder = new SftpTransferFolder();
        await using SftpPair pair = await SftpPair.OpenAsync(new SftpPeerFiles());
        await Assert.ThrowsAsync<FileNotFoundException>(() =>
            pair.Client.UploadFileAsync(folder.At("missing"), "target", cancellationToken: Token)
        );
        IOException refused = await Assert.ThrowsAsync<IOException>(() =>
            pair.Client.UploadFileAsync(folder.At("."), "target", cancellationToken: Token)
        );
        Assert.Contains("is a directory", refused.Message, StringComparison.Ordinal);
        Assert.Empty(pair.Asked);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_link_to_the_source_is_followed()
    {
        using var folder = new SftpTransferFolder();
        folder.Write("real", "content"u8);
        folder.AddLink("link", "real");
        folder.AddLink("again", "link");
        var files = new SftpPeerFiles();
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        SftpTransferResult result = await pair.Client.UploadFileAsync(folder.At("again"), "target", cancellationToken: Token);
        Assert.Equal(new SftpTransferResult { Length = 7 }, result);
        Assert.Equal("content"u8, files.Read("target"));
    }

    [Theory(Timeout = 30_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_stream_is_read_from_where_it_stands_and_stays_open(bool canSeek)
    {
        var files = new SftpPeerFiles();
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        using var source = new SftpPatternStream(Piece + 100, canSeek: canSeek);
        source.ReadExactly(new byte[60]);
        SftpTransferResult result = await pair.Client.UploadFileAsync(source, "target", cancellationToken: Token);
        Assert.Equal(new SftpTransferResult { Length = Piece + 40 }, result);
        Assert.Equal(SftpTransferFace.Pattern(Piece + 100)[60..], files.Read("target"));
        Assert.False(source.IsDisposed, "Somebody has closed the stream.");
    }

    // A pipe or a network hands out what it has. A WRITE is filled all the same, or a file would take a thousand small ones.
    [Fact(Timeout = 30_000)]
    public async Task A_stream_that_gives_little_at_a_time_makes_no_small_writes()
    {
        var files = new SftpPeerFiles();
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        await using var source = new DrippingStream(SftpTransferFace.Pattern(Piece + 100), 10_000);
        await pair.Client.UploadFileAsync(source, "target", cancellationToken: Token);
        Assert.Equal([Piece, 100], pair.Sent(SftpMessageType.Write).Select(static write => write.Length));
        Assert.Equal(SftpTransferFace.Pattern(Piece + 100), files.Read("target"));
    }

    [Fact(Timeout = 30_000)]
    public async Task What_a_stream_throws_comes_out_as_it_is_and_the_old_file_stays()
    {
        var files = new SftpPeerFiles();
        files.AddFile("target", "old"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        var broken = new InvalidOperationException("The tape is torn.");
        using var source = new SftpPatternStream(3 * Piece, position => ThrowBehind(Piece, position, broken));
        Exception? thrown = await Record.ExceptionAsync(() =>
            pair.Client.UploadFileAsync(source, "target", cancellationToken: Token)
        );
        Assert.Same(broken, thrown);
        Assert.False(source.IsDisposed, "Somebody has closed the stream.");
        await ExpectOnlyOldAsync(pair, files);
    }

    [Fact(Timeout = 30_000)]
    public async Task What_cannot_work_is_refused_before_anything_is_asked()
    {
        using var folder = new SftpTransferFolder();
        string source = folder.Write("source", "new"u8);
        using var stream = new SftpPatternStream(3);
        var closed = new MemoryStream();
        closed.Dispose();
        await using SftpPair pair = await SftpPair.OpenAsync(new SftpPeerFiles());
        SftpClient client = pair.Client;
        Assert.Equal("localPath", Refused(() => client.UploadFileAsync((string)null!, "target")).ParamName);
        Assert.Equal("localPath", Refused(() => client.UploadFileAsync("", "target")).ParamName);
        Assert.Equal("remotePath", Refused(() => client.UploadFileAsync(source, null!)).ParamName);
        Assert.Equal("remotePath", Refused(() => client.UploadFileAsync(source, "a\0b")).ParamName);
        Assert.Equal("remotePath", Refused(() => client.UploadFileAsync(stream, "")).ParamName);
        Assert.Equal("source", Refused(() => client.UploadFileAsync((Stream)null!, "target")).ParamName);
        Assert.Equal("source", Refused(() => client.UploadFileAsync(closed, "target")).ParamName);
        Expect("MaxConcurrentFiles is 0; it must be from 1 to 64", new SftpTransferOptions { MaxConcurrentFiles = 0 });
        Expect("MaxConcurrentFiles is 65; it must be from 1 to 64", new SftpTransferOptions { MaxConcurrentFiles = 65 });
        Expect("InPlace is True; it must be False", new SftpTransferOptions { InPlace = true, Resume = true });
        ExpectForStream("Resume is True; it must be False", new SftpTransferOptions { Resume = true });
        ExpectForStream("PreserveTimes is True; it must be False", new SftpTransferOptions { PreserveTimes = true });
        ExpectForStream("PreservePermissions is True; it must be False", new SftpTransferOptions { PreservePermissions = true });
        Assert.Empty(pair.Asked);

        void Expect(string start, SftpTransferOptions options)
        {
            string message = Refused(() => client.UploadFileAsync(source, "target", options)).Message;
            Assert.StartsWith(start, message, StringComparison.Ordinal);
        }

        void ExpectForStream(string start, SftpTransferOptions options)
        {
            string message = Refused(() => client.UploadFileAsync(stream, "target", options)).Message;
            Assert.StartsWith(start, message, StringComparison.Ordinal);
        }

        // It comes from the call itself, and not from its task.
        static ArgumentException Refused(Func<Task> call) =>
            Assert.ThrowsAny<ArgumentException>(() =>
            {
                _ = call();
            });
    }

    // What an application changes afterwards is for its next call.
    [Fact(Timeout = 30_000)]
    public async Task A_call_goes_by_the_options_as_they_were_when_it_began()
    {
        var files = new SftpPeerFiles();
        files.AddFile("target", "old"u8);
        var changing = new SftpTransferOptions();
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                changing.Overwrite = false;
                changing.InPlace = true;
                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        changing.Overwrite = true;
        changing.InPlace = false;
        using var source = new SftpPatternStream(3);
        await pair.Client.UploadFileAsync(source, "target", changing, cancellationToken: Token);
        Assert.Equal(SftpTransferFace.Pattern(3), files.Read("target"));
        Assert.Contains("Open target.*.part", pair.Story());
    }

    private static async Task ExpectOnlyOldAsync(SftpPair pair, SftpPeerFiles files)
    {
        await pair.SettleAsync(() => files.Paths.Count == 1);
        Assert.Equal(["/home/user/target"], files.Paths);
        Assert.Equal("old", Encoding.UTF8.GetString(files.Read("target")));
    }

    private static void ThrowBehind(long limit, long position, Exception failure)
    {
        if (position >= limit)
        {
            throw failure;
        }
    }

    // Gives no more than so many bytes at a time.
    private sealed class DrippingStream(byte[] content, int most) : MemoryStream(content)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, most)], cancellationToken);
    }
}

// What an upload does about the name that its file is to have, about the permissions and about what is there already.
internal sealed class SftpUploadTargetTests
{
    // What a message ends with where the way without a second file may do better.
    private const string Hint = "With InPlace an upload writes to the file itself and needs no second one beside it.";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = 30_000)]
    public async Task The_old_file_is_there_until_the_new_one_is_whole()
    {
        var files = new SftpPeerFiles();
        files.AddFile("target", "old"u8);
        List<string> seen = [];
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type is SftpMessageType.Write or SftpMessageType.Close or SftpMessageType.Stat)
                {
                    seen.Add($"{request.Type}: {TextOf(files, "target")}, {files.Paths.Count} files");
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        await UploadAsync(pair, "target");
        Assert.Equal(["Write: old, 2 files", "Close: old, 2 files", "Stat: old, 2 files"], seen);
        Assert.Equal("new", TextOf(files, "target"));
        Assert.Equal(["/home/user/target"], files.Paths);
    }

    // The digits differ each time, so two uploads to one target never write to one file. The name keeps to the 255 bytes that a
    // file system takes, and the characters of the target's stay whole.
    [Fact(Timeout = 30_000)]
    public async Task The_file_stands_beside_its_target_under_a_name_of_its_own()
    {
        string longest = new string('\u00E9', 127) + "x";
        Assert.Equal(255, Encoding.UTF8.GetByteCount(longest));
        var files = new SftpPeerFiles();
        files.AddDirectory("folder");
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        await UploadAsync(pair, "folder/target");
        await UploadAsync(pair, "folder/target");
        await UploadAsync(pair, longest);
        SftpPeerRequest[] opened = pair.Sent(SftpMessageType.Open);
        Assert.Equal(3, opened.Length);
        Assert.All(opened[..2], static open => Assert.Matches(@"^folder/target\.[0-9a-f]{16}\.part$", open.Path));
        Assert.NotEqual(opened[0].Path, opened[1].Path);
        Assert.Matches(@"^\u00E9+\.[0-9a-f]{16}\.part$", opened[2].Path);
        Assert.All(
            opened,
            static open => Assert.Equal(SftpOpenFlags.Write | SftpOpenFlags.Create | SftpOpenFlags.Exclusive, open.Flags)
        );
        Assert.Equal(["/home/user/folder", "/home/user/folder/target", $"/home/user/{longest}"], files.Paths);
    }

    // A link that leads nowhere is something that is there, too.
    [Theory(Timeout = 30_000)]
    [InlineData("target", false)]
    [InlineData("target", true)]
    [InlineData("nowhere", false)]
    public async Task With_Overwrite_off_what_is_there_stays(string path, bool isInPlace)
    {
        var files = new SftpPeerFiles();
        files.AddFile("target", "old"u8);
        files.AddLink("nowhere", "missing");
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        var careful = new SftpTransferOptions { Overwrite = false, InPlace = isInPlace };
        SftpException taken = await Assert.ThrowsAsync<SftpException>(() => UploadAsync(pair, path, careful));
        Assert.Equal((SftpError.FileAlreadyExists, path), (taken.Reason, taken.Path));
        Assert.Equal($"\"{path}\" already exists on the server.", taken.Message);
        Assert.Equal([$"LStat {path}"], pair.Asked);
        Assert.Equal("old", TextOf(files, "target"));
        Assert.Equal(["/home/user/nowhere", "/home/user/target"], files.Paths);
    }

    // The name was free when the call began. By the time it no longer is, the server has every byte, so they are kept and the
    // message says where.
    [Fact(Timeout = 30_000)]
    public async Task With_Overwrite_off_a_file_that_appears_meanwhile_stays()
    {
        var files = new SftpPeerFiles();
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type == SftpMessageType.Write)
                {
                    files.AddFile("target", "other"u8);
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpException taken = await Assert.ThrowsAsync<SftpException>(() =>
            UploadAsync(pair, "target", new SftpTransferOptions { Overwrite = false })
        );
        Assert.Equal(SftpError.FileAlreadyExists, taken.Reason);
        await pair.SettleAsync();
        ExpectKept(files, taken, "other");
        Assert.DoesNotContain(Hint, taken.Message, StringComparison.Ordinal);
    }

    [Fact(Timeout = 30_000)]
    public async Task With_Overwrite_off_a_file_that_appears_meanwhile_is_not_written_in_place_either()
    {
        var files = new SftpPeerFiles();
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type == SftpMessageType.Open)
                {
                    files.AddFile("target", "other"u8);
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpException taken = await Assert.ThrowsAsync<SftpException>(() =>
            UploadAsync(pair, "target", new SftpTransferOptions { Overwrite = false, InPlace = true })
        );
        Assert.Equal((SftpError.FileAlreadyExists, "target"), (taken.Reason, taken.Path));
        Assert.Equal("other", TextOf(files, "target"));
        Assert.Empty(pair.Sent(SftpMessageType.Write));
        Assert.Empty(pair.Sent(SftpMessageType.Remove));
    }

    [Theory(Timeout = 30_000)]
    [InlineData("folder", true, false, "\"folder\" is a directory, and a file needs a path of its own.")]
    [InlineData("folder", true, true, "\"folder\" is a directory, and a file needs a path of its own.")]
    [InlineData("folder", false, false, "\"folder\" is a directory, and a file needs a path of its own.")]
    [InlineData("link", true, false, "\"link\" is a directory, and a file needs a path of its own.")]
    [InlineData("folder/", true, false, "\"folder/\" is the path of a directory, and a file needs one of its own.")]
    [InlineData("missing/", true, false, "\"missing/\" is the path of a directory, and a file needs one of its own.")]
    public async Task A_directory_is_no_path_for_a_file(string path, bool overwrites, bool isInPlace, string message)
    {
        var files = new SftpPeerFiles();
        files.AddDirectory("folder");
        files.AddLink("link", "folder");
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        var options = new SftpTransferOptions { Overwrite = overwrites, InPlace = isInPlace };
        SftpException refused = await Assert.ThrowsAsync<SftpException>(() => UploadAsync(pair, path, options));
        Assert.Equal(message, refused.Message);
        Assert.Equal((overwrites ? SftpError.Failure : SftpError.FileAlreadyExists, path), (refused.Reason, refused.Path));
        Assert.Empty(pair.Sent(SftpMessageType.Open));
        Assert.Equal(["/home/user/folder", "/home/user/link"], files.Paths);
    }

    // A pipe or a device. A file in its place would cut off whoever reads it.
    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_is_no_regular_file_is_written_in_place_or_not_at_all(bool isInPlace)
    {
        var files = new SftpPeerFiles();
        files.AddFile("pipe", ""u8);
        var options = new SftpServerPeerOptions
        {
            Script = static request =>
                request.Type is SftpMessageType.LStat or SftpMessageType.Stat
                    ? request.Show(new SftpAttributes { Type = SftpFileType.Other, Length = 0 })
                    : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        Task<SftpTransferResult> upload = UploadAsync(pair, "pipe", new SftpTransferOptions { InPlace = isInPlace });
        if (isInPlace)
        {
            // It has no length that could be wrong.
            Assert.Equal(new SftpTransferResult { Length = 3 }, await upload);
            Assert.Equal("new", TextOf(files, "pipe"));
            return;
        }

        SftpException refused = await Assert.ThrowsAsync<SftpException>(() => upload);
        Assert.Equal($"\"pipe\" is no regular file, and a file would take its place. {Hint}", refused.Message);
        Assert.Equal(["LStat pipe"], pair.Asked);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_link_is_followed_and_stays()
    {
        var files = new SftpPeerFiles();
        files.AddFile("deep/real", "old"u8);
        files.AddLink("link", "deep/real");
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        await UploadAsync(pair, "link");
        Assert.Equal(
            [
                "LStat link",
                "RealPath link",
                "LStat /home/user/deep/real",
                "Open /home/user/deep/real.*.part",
                "FStat /home/user/deep/real.*.part",
                "Write /home/user/deep/real.*.part",
                "Close /home/user/deep/real.*.part",
                "Stat /home/user/deep/real.*.part",
                "posix-rename /home/user/deep/real.*.part /home/user/deep/real",
            ],
            pair.Story()
        );
        Assert.Equal(["/home/user/deep", "/home/user/deep/real", "/home/user/link"], files.Paths);
        Assert.Equal(SftpFileType.SymbolicLink, files.Find("link")?.Type);
        Assert.Equal("new", TextOf(files, "deep/real"));
    }

    [Fact(Timeout = 30_000)]
    public async Task A_link_that_leads_nowhere_gets_the_file_that_it_waits_for()
    {
        var files = new SftpPeerFiles();
        files.AddLink("link", "missing");
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        await UploadAsync(pair, "link");
        Assert.Equal(["/home/user/link", "/home/user/missing"], files.Paths);
        Assert.Equal(SftpFileType.SymbolicLink, files.Find("link")?.Type);
        Assert.Equal("new", TextOf(files, "missing"));
    }

    // Some servers clean the path of a link and do not follow it. The file would take the place of the link then, and what that
    // leads to would keep its old content without a word.
    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_link_that_the_server_does_not_resolve_is_not_replaced(bool isInPlace)
    {
        var files = new SftpPeerFiles();
        files.AddFile("real", "old"u8);
        files.AddLink("link", "real");
        var options = new SftpServerPeerOptions
        {
            Script = static request =>
                request is { Type: SftpMessageType.RealPath, Path: "link" } ? request.Names("/home/user/link") : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        Task<SftpTransferResult> upload = UploadAsync(pair, "link", new SftpTransferOptions { InPlace = isInPlace });
        if (isInPlace)
        {
            await upload;
            Assert.Equal("new", TextOf(files, "real"));
        }
        else
        {
            SftpException refused = await Assert.ThrowsAsync<SftpException>(() => upload);
            Assert.Equal($"\"link\" is a link, and the server does not say what it leads to. {Hint}", refused.Message);
            Assert.Equal("old", TextOf(files, "real"));
        }

        Assert.Equal(["/home/user/link", "/home/user/real"], files.Paths);
        Assert.Equal(SftpFileType.SymbolicLink, files.Find("link")?.Type);
    }

    // It would go into the next requests as it is.
    [Theory(Timeout = 30_000)]
    [InlineData("nothing")]
    [InlineData("a NUL")]
    [InlineData("more than a path can have")]
    public async Task An_answer_that_is_no_path_is_not_used_as_one(string answer)
    {
        string name = answer switch
        {
            "nothing" => "",
            "a NUL" => "/home/user/a\0b",
            _ => "/" + new string('a', 4_096),
        };
        var files = new SftpPeerFiles();
        files.AddLink("link", "real");
        var options = new SftpServerPeerOptions
        {
            Script = request => request is { Type: SftpMessageType.RealPath, Path: "link" } ? request.Names(name) : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpException refused = await Assert.ThrowsAsync<SftpException>(() => UploadAsync(pair, "link"));
        Assert.Equal("\"link\" is a link, and the server gave no usable path for what it leads to.", refused.Message);
        Assert.Equal(["LStat link", "RealPath link"], pair.Asked);
    }

    // Some directories take files and tell nothing about them. That is no reason to refuse an upload, unless nothing may be
    // replaced: then nobody knows.
    [Theory(Timeout = 30_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_server_that_does_not_tell_what_is_there_gets_the_file_all_the_same(bool overwrites)
    {
        var files = new SftpPeerFiles();
        var options = new SftpServerPeerOptions
        {
            Script = static request =>
                request.Type is SftpMessageType.LStat or SftpMessageType.Stat ? request.Refuse(SftpError.PermissionDenied) : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        Task<SftpTransferResult> upload = UploadAsync(pair, "target", new SftpTransferOptions { Overwrite = overwrites });
        if (overwrites)
        {
            await upload;
            Assert.Equal("new", TextOf(files, "target"));
            return;
        }

        SftpException refused = await Assert.ThrowsAsync<SftpException>(() => upload);
        Assert.Equal((SftpError.PermissionDenied, "target"), (refused.Reason, refused.Path));
        Assert.Equal(["LStat target"], pair.Asked);
    }

    // The file may be written, and its directory takes no second one.
    [Fact(Timeout = 30_000)]
    public async Task Where_no_file_can_be_made_the_message_names_the_way_that_works()
    {
        var files = new SftpPeerFiles();
        files.AddFile("locked/target", "old"u8);
        files.AddDirectory("locked", SftpTransferFace.Mode("555"));
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        SftpException refused = await Assert.ThrowsAsync<SftpException>(() => UploadAsync(pair, "locked/target"));
        Assert.Equal(SftpError.PermissionDenied, refused.Reason);
        Assert.StartsWith(
            "The server refused to open \"locked/target.*.part\"",
            SftpTransferFace.Mask(refused.Message),
            StringComparison.Ordinal
        );
        Assert.EndsWith(Hint, refused.Message, StringComparison.Ordinal);
        await UploadAsync(pair, "locked/target", new SftpTransferOptions { InPlace = true });
        Assert.Equal("new", TextOf(files, "locked/target"));
    }

    [Theory(Timeout = 30_000)]
    [InlineData(SftpError.Failure, true)]
    [InlineData(SftpError.OperationUnsupported, true)]
    [InlineData(SftpError.NoSuchFile, false)]
    public async Task Only_a_refusal_that_InPlace_may_get_round_speaks_of_it(SftpError code, bool mayHelp)
    {
        var options = new SftpServerPeerOptions
        {
            Script = request => request.Type == SftpMessageType.Open ? request.Refuse(code) : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(new SftpPeerFiles(), options);
        SftpException refused = await Assert.ThrowsAsync<SftpException>(() => UploadAsync(pair, "target"));
        Assert.Equal(code, refused.Reason);
        Assert.Equal(mayHelp, refused.Message.EndsWith(Hint, StringComparison.Ordinal));
        Assert.Empty(pair.Sent(SftpMessageType.Write));
    }

    // 86 characters of three bytes, on a disk that holds 255 bytes in a name. That of the unfinished file, cut to fit, would let
    // every byte through before the rename is refused.
    [Fact(Timeout = 30_000)]
    public async Task A_name_that_is_too_long_for_the_server_is_refused_before_the_first_byte()
    {
        var files = new SftpPeerFiles();
        var options = new SftpServerPeerOptions
        {
            Script = static request =>
                Encoding.UTF8.GetByteCount(request.NewPath ?? request.Path ?? "") > 255
                    ? request.Refuse(SftpError.Failure)
                    : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        await Assert.ThrowsAsync<SftpException>(() => UploadAsync(pair, new string('\u6587', 86)));
        await pair.SettleAsync();
        Assert.Empty(pair.Sent(SftpMessageType.Write));
        Assert.Empty(files.Partials());
    }

    // The bytes are all there by then, and to send them once more would be a pity.
    [Theory(Timeout = 30_000)]
    [InlineData(SftpError.PermissionDenied, true)]
    [InlineData(SftpError.OperationUnsupported, true)]
    [InlineData(SftpError.Failure, false)]
    public async Task A_refused_name_costs_nobody_the_upload(SftpError code, bool mayHelp)
    {
        var files = new SftpPeerFiles();
        files.AddFile("target", "old"u8);
        var options = new SftpServerPeerOptions
        {
            Script = request =>
                request.Type == SftpMessageType.Rename || request.Extension == "posix-rename@openssh.com"
                    ? request.Refuse(code)
                    : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpException refused = await Assert.ThrowsAsync<SftpException>(() => UploadAsync(pair, "target"));
        Assert.Equal(code, refused.Reason);
        Assert.Equal(mayHelp, refused.Message.EndsWith(Hint, StringComparison.Ordinal));
        await pair.SettleAsync();
        ExpectKept(files, refused, "old");
    }

    // Somebody has cleaned up. Then a message that names a file would name none.
    [Fact(Timeout = 30_000)]
    public async Task A_file_that_is_gone_before_it_gets_its_name_is_not_said_to_be_kept()
    {
        var files = new SftpPeerFiles();
        files.AddFile("target", "old"u8);
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Extension == "posix-rename@openssh.com")
                {
                    files.Remove(request.Path!);
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpException missing = await Assert.ThrowsAsync<SftpException>(() => UploadAsync(pair, "target"));
        Assert.Equal(SftpError.NoSuchFile, missing.Reason);
        Assert.DoesNotContain("kept", missing.Message, StringComparison.Ordinal);
        Assert.Equal("old", TextOf(files, "target"));
    }

    [Theory(Timeout = 30_000)]
    [InlineData(true, true, SftpOpenFlags.Truncate)]
    [InlineData(false, true, SftpOpenFlags.Truncate)]
    [InlineData(false, false, SftpOpenFlags.Exclusive)]
    public async Task In_place_the_file_itself_is_written(bool isThere, bool overwrites, SftpOpenFlags flag)
    {
        var files = new SftpPeerFiles();
        if (isThere)
        {
            files.AddFile("target", "a longer old text"u8, SftpTransferFace.Mode("600"));
        }

        await using SftpPair pair = await SftpPair.OpenAsync(files);
        var options = new SftpTransferOptions { InPlace = true, Overwrite = overwrites };
        SftpTransferResult result = await UploadAsync(pair, "target", options);
        Assert.Equal(new SftpTransferResult { Length = 3 }, result);
        Assert.Equal(["LStat target", "Open target", "Write target", "Close target", "Stat target"], pair.Story());
        Assert.Equal(SftpOpenFlags.Write | SftpOpenFlags.Create | flag, Assert.Single(pair.Sent(SftpMessageType.Open)).Flags);
        Assert.Equal("new", TextOf(files, "target"));
        Assert.Equal(SftpTransferFace.Mode(isThere ? "600" : "644"), files.Find("target")?.Permissions);
    }

    // The old bytes are gone from the first moment on, so there is nothing to go back to. What the server has stays.
    [Fact(Timeout = 30_000)]
    public async Task In_place_a_failure_leaves_the_file_cut_short()
    {
        const int Piece = SftpTransferFace.Piece;
        var files = new SftpPeerFiles();
        files.AddFile("target", "old"u8);
        var options = new SftpServerPeerOptions
        {
            Script = static request =>
                request is { Type: SftpMessageType.Write, Offset: Piece } ? request.Refuse(SftpError.Failure) : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        using var source = new SftpPatternStream(Piece + 1);
        await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.UploadFileAsync(source, "target", new SftpTransferOptions { InPlace = true }, cancellationToken: Token)
        );
        await pair.SettleAsync();
        Assert.Equal(SftpTransferFace.Pattern(Piece), files.Read("target"));
        Assert.Empty(pair.Sent(SftpMessageType.Remove));
    }

    // Some servers give a new file other bits than it was made with, 0644 here. What makes it more open than the finished file
    // goes before the first byte is there to be read, and the owner can always write.
    [Theory(Timeout = 30_000)]
    [InlineData("600", SftpServerHabits.None, "600")]
    [InlineData("600", SftpServerHabits.IgnoresPermissions, "600")]
    [InlineData("640", SftpServerHabits.IgnoresPermissions, "640")]
    [InlineData("400", SftpServerHabits.IgnoresPermissions, "600")]
    [InlineData("444", SftpServerHabits.None, "644")]
    [InlineData("666", SftpServerHabits.None, "644")]
    [InlineData("4755", SftpServerHabits.None, "755")]
    public async Task A_replaced_file_leaves_its_permissions_and_nobody_reads_it_before(
        string replaced,
        SftpServerHabits habits,
        string whileWritten
    )
    {
        var files = new SftpPeerFiles();
        files.AddFile("target", "old"u8, SftpTransferFace.Mode(replaced));
        List<UnixFileMode?> seen = [];
        var options = new SftpServerPeerOptions
        {
            Habits = habits,
            Script = request =>
            {
                if (request.Type == SftpMessageType.Write)
                {
                    seen.Add(files.Find(request.Path!)?.Permissions);
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpTransferResult result = await UploadAsync(pair, "target");
        Assert.Equal(new SftpTransferResult { Length = 3 }, result);
        Assert.Equal([SftpTransferFace.Mode(whileWritten)], seen);

        // Set-user-id and its kind never travel: whoever wrote the new content may not be whom the old one was trusted to.
        Assert.Equal(SftpTransferFace.Mode(replaced) & SftpTransferFace.Mode("777"), files.Find("target")?.Permissions);
    }

    // The server's umask, 0022 here, applies to a new file and to nothing that somebody has asked for.
    [Theory(Timeout = 30_000)]
    [InlineData("640", "", false, false, "640")]
    [InlineData("666", "", false, false, "644")]
    [InlineData("444", "", false, false, "444")]
    [InlineData("640", "604", false, false, "604")]
    [InlineData("666", "", true, false, "666")]
    [InlineData("4755", "", true, false, "755")]
    [InlineData("400", "644", true, false, "400")]
    [InlineData("640", "", false, true, "640")]
    [InlineData("640", "604", false, true, "604")]
    [InlineData("640", "604", true, true, "640")]
    public async Task A_new_file_has_the_permissions_of_its_source_as_far_as_the_server_gives_them(
        string source,
        string replaced,
        bool preserves,
        bool isInPlace,
        string finished
    )
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no permission bits.");
        using var folder = new SftpTransferFolder();
        string path = folder.Write("source", "new"u8);
        folder.SetBits("source", source);
        var files = new SftpPeerFiles();
        if (replaced.Length > 0)
        {
            files.AddFile("target", "old"u8, SftpTransferFace.Mode(replaced));
        }

        UnixFileMode most = SftpTransferFace.Mode(finished) | SftpTransferFace.Mode("600");
        List<string> tooOpen = [];
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                UnixFileMode present = files.Find(request.Path ?? "target")?.Permissions ?? UnixFileMode.None;
                if (request.Type == SftpMessageType.Write && (present & ~most) != UnixFileMode.None)
                {
                    tooOpen.Add($"{present}");
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpTransferResult result = await pair.Client.UploadFileAsync(
            path,
            "target",
            new SftpTransferOptions { PreservePermissions = preserves, InPlace = isInPlace },
            cancellationToken: Token
        );
        Assert.Equal(new SftpTransferResult { Length = 3 }, result);
        Assert.Equal(SftpTransferFace.Mode(finished), files.Find("target")?.Permissions);
        Assert.Empty(tooOpen);
        Assert.Equal("new", TextOf(files, "target"));
    }

    // The bytes are there, and more people can read them than should. The caller hears of it.
    [Fact(Timeout = 30_000)]
    public async Task Permissions_that_the_server_does_not_take_away_are_told()
    {
        var files = new SftpPeerFiles();
        files.AddFile("target", "old"u8, SftpTransferFace.Mode("600"));
        var options = new SftpServerPeerOptions
        {
            Habits = SftpServerHabits.IgnoresPermissions,
            Script = static request =>
                request.Type == SftpMessageType.FSetStat ? request.Refuse(SftpError.OperationUnsupported) : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpTransferResult result = await UploadAsync(pair, "target");
        Assert.Equal(new SftpTransferResult { Length = 3, AttributesRefused = true }, result);
        Assert.Equal("new", TextOf(files, "target"));
    }

    [Fact(Timeout = 30_000)]
    public async Task A_server_that_tells_no_types_is_taken_to_have_files()
    {
        var files = new SftpPeerFiles();
        files.AddFile("target", "old"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(
            files,
            new SftpServerPeerOptions { Habits = SftpServerHabits.NoPermissions }
        );
        Assert.Equal(new SftpTransferResult { Length = 3 }, await UploadAsync(pair, "target"));
        Assert.Equal("new", TextOf(files, "target"));
        Assert.Equal(["/home/user/target"], files.Paths);
    }

    // Its link looks like a file, so nobody asks where it leads.
    [Fact(Timeout = 30_000)]
    public async Task A_server_that_tells_no_types_has_a_link_replaced()
    {
        var files = new SftpPeerFiles();
        files.AddFile("real", "old"u8);
        files.AddLink("link", "real");
        await using SftpPair pair = await SftpPair.OpenAsync(
            files,
            new SftpServerPeerOptions { Habits = SftpServerHabits.NoPermissions }
        );
        Assert.Equal(new SftpTransferResult { Length = 3 }, await UploadAsync(pair, "link"));
        Assert.Equal(SftpFileType.File, files.Find("link")?.Type);
        Assert.Equal("new", TextOf(files, "link"));
        Assert.Equal("old", TextOf(files, "real"));
    }

    // "new" as the content.
    private static async Task<SftpTransferResult> UploadAsync(SftpPair pair, string path, SftpTransferOptions? options = null)
    {
        using var source = new MemoryStream("new"u8.ToArray());
        return await pair.Client.UploadFileAsync(source, path, options, cancellationToken: Token);
    }

    // The new content lies beside the target, which has what it had, and the message says under which name.
    private static void ExpectKept(SftpPeerFiles files, SftpException refused, string there)
    {
        Assert.Equal(there, TextOf(files, "target"));
        string kept = Assert.Single(files.Partials());
        Assert.Equal("new", TextOf(files, kept));
        string name = kept[(SftpPeerFiles.Home.Length + 1)..];
        Assert.Contains($"The new content is whole and is kept as \"{name}\".", refused.Message, StringComparison.Ordinal);
    }

    private static string TextOf(SftpPeerFiles files, string path) => Encoding.UTF8.GetString(files.Read(path));
}

// What is on the server where an upload does not come to its end: after every single request, on a server that replaces a file in
// one step and on one that takes several.
internal sealed class SftpUploadCutTests
{
    private const int Length = (2 * SftpTransferFace.Piece) + 17;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // LSTAT, OPEN, FSTAT, three WRITEs, CLOSE, STAT and the extension's rename, or in its place five requests: a RENAME that is
    // refused, an LSTAT, the old file aside, the new one to its name, and the old one deleted.
    [Theory(Timeout = 60_000)]
    [InlineData(true, false, 9)]
    [InlineData(true, true, 9)]
    [InlineData(false, false, 13)]
    [InlineData(false, true, 13)]
    public async Task Wherever_the_line_goes_dead_both_contents_can_be_found(bool hasExtension, bool isDone, int requests)
    {
        int cuts = 0;
        while (true)
        {
            var files = new SftpPeerFiles();
            files.AddFile("target", "old"u8);
            Exception? ended = await UploadAsync(
                files,
                hasExtension,
                SftpTransferFace.CutAt(cuts + 1, isDone, SftpTransferFace.Die),
                Token
            );
            if (ended is null)
            {
                Assert.Equal(["/home/user/target"], files.Paths);
                Assert.Equal(SftpTransferFace.Pattern(Length), files.Read("target"));
                break;
            }

            Assert.IsAssignableFrom<RemoteException>(ended);
            files.ExpectBoth(SftpTransferFace.Pattern(Length), ended);
            cuts++;
        }

        Assert.Equal(requests, cuts);
    }

    // A cancelled call leaves nothing behind, and once the old file has begun to move it no longer listens.
    [Theory(Timeout = 60_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Wherever_it_is_cancelled_one_whole_file_is_there(bool hasExtension)
    {
        int cancelled = 0;
        for (int number = 1; ; number++)
        {
            var files = new SftpPeerFiles();
            files.AddFile("target", "old"u8);
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
            bool isReached = false;
            Exception? ended = await UploadAsync(
                files,
                hasExtension,
                SftpTransferFace.CutAt(number, false, Cancel),
                cancel.Token
            );
            Assert.Equal(["/home/user/target"], files.Paths);
            bool isNew = !files.Read("target").AsSpan().SequenceEqual("old"u8);
            if (isNew)
            {
                Assert.Equal(SftpTransferFace.Pattern(Length), files.Read("target"));
            }

            if (ended is null)
            {
                Assert.True(isNew, "The call has ended well, and the file is the old one.");
            }
            else
            {
                Assert.IsAssignableFrom<OperationCanceledException>(ended);
                cancelled++;
            }

            if (!isReached)
            {
                break;
            }

            void Cancel()
            {
                isReached = true;
                cancel.Cancel();
            }
        }

        // Whatever comes before the first request that moves a file.
        Assert.InRange(cancelled, hasExtension ? 8 : 10, hasExtension ? 9 : 10);
    }

    // The exception, or null. When it returns, the client has nothing left to do: an upload that ends well waits for every answer,
    // and one that was cancelled is waited for here. To ask after the others would be one more request to count.
    private static async Task<Exception?> UploadAsync(
        SftpPeerFiles files,
        bool hasExtension,
        Func<SftpPeerRequest, SftpPeerAnswer?> script,
        CancellationToken cancellationToken
    )
    {
        SftpServerPeerOptions options = SftpFace.Without(
            hasExtension ? SftpExtensions.None : SftpExtensions.PosixRename,
            script: script
        );
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        using var source = new SftpPatternStream(Length);
        Exception? ended = await Record.ExceptionAsync(() =>
            pair.Client.UploadFileAsync(source, "target", cancellationToken: cancellationToken)
        );
        if (ended is OperationCanceledException)
        {
            await pair.SettleAsync(() => files.Paths.Count == 1);
        }

        return ended;
    }
}
