using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Sftp.Transfers;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;

namespace Darkraise.Tests.Remote.Sftp;

// Downloads that go on where an earlier call was ended, and what keeps them from mixing two files. SftpUploadResumeTests has the
// other way.
internal sealed class SftpDownloadResumeTests
{
    private const int Piece = SftpTransferFace.Piece;
    private const int Length = (3 * Piece) + 17;

    // How much of what is there is held against the source.
    private const int Compared = 256 * 1024;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The line goes dead at a READ: the second, the third, the one behind the end. Or at the FSTAT that comes last, when every
    // byte is there. Behind that many bytes the next call goes on.
    [Theory(Timeout = 30_000)]
    [InlineData(5, Piece)]
    [InlineData(6, 2 * Piece)]
    [InlineData(8, Length)]
    [InlineData(9, Length)]
    public async Task A_download_goes_on_behind_what_an_earlier_one_has_left(int request, int kept)
    {
        using var folder = new SftpTransferFolder();
        folder.Write("file", "old"u8);
        var files = new SftpPeerFiles();
        files.AddPattern("file", Length);
        string partial = await LeaveAsync(files, folder, request);
        Assert.Equal("old", folder.ReadText("file"));
        Assert.Equal(SftpTransferFace.Pattern(kept), folder.Read(partial));

        await using SftpPair pair = await SftpPair.OpenAsync(files);
        SftpTransferResult result = await DownloadAsync(pair, folder);
        Assert.Equal(new SftpTransferResult { Length = Length, ResumedFrom = kept }, result);
        Assert.Equal(SftpTransferFace.Pattern(Length), folder.Read("file"));
        Assert.Equal(["file"], folder.Names);

        // Nothing else of what is there comes over the line again.
        Assert.Equal(Math.Max(0, kept - Compared), pair.Sent(SftpMessageType.Read).Min(static read => read.Offset));
    }

    [Fact(Timeout = 30_000)]
    public async Task A_cancelled_download_leaves_what_it_has()
    {
        using var folder = new SftpTransferFolder();
        var files = new SftpPeerFiles();
        files.AddPattern("file", Length);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var options = new SftpServerPeerOptions { Script = SftpTransferFace.CutAt(6, isDone: false, cancel.Cancel) };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DownloadAsync(pair, folder, cancel.Token));
        byte[] kept = folder.Read(folder.Partial!);
        Assert.InRange(kept.Length, 1, Length);
        Assert.Equal(SftpTransferFace.Pattern(kept.Length), kept);

        SftpTransferResult result = await DownloadAsync(pair, folder);
        Assert.Equal(new SftpTransferResult { Length = Length, ResumedFrom = kept.Length }, result);
        Assert.Equal(SftpTransferFace.Pattern(Length), folder.Read("file"));
        Assert.Equal(["file"], folder.Names);
    }

    // Whatever a download is about when it ends, what an earlier one has left is there for the next one, and never with a byte that
    // does not belong to it.
    [Theory(Timeout = 60_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Wherever_a_download_ends_that_goes_on_with_another_nothing_is_lost(bool isCancelled)
    {
        using var folder = new SftpTransferFolder();
        folder.Write("file", "old"u8);
        var files = new SftpPeerFiles();
        files.AddPattern("file", Length);
        string partial = await LeaveAsync(files, folder, 5);
        int kept = Piece;
        int ends = 0;
        while (true)
        {
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
            Action end = isCancelled ? cancel.Cancel : SftpTransferFace.Die;
            var options = new SftpServerPeerOptions { Script = SftpTransferFace.CutAt(ends + 1, isDone: false, end) };
            await using SftpPair pair = await SftpPair.OpenAsync(files, options);
            if (await Record.ExceptionAsync(() => DownloadAsync(pair, folder, cancel.Token)) is null)
            {
                break;
            }

            ends++;
            Assert.Equal("old", folder.ReadText("file"));
            Assert.Equal(["file", partial], folder.Names);
            byte[] left = folder.Read(partial);
            Assert.InRange(left.Length, kept, Length);
            Assert.Equal(SftpTransferFace.Pattern(left.Length), left);
            kept = left.Length;
        }

        // STAT, OPEN and FSTAT, three READs that compare or two, the others, and an FSTAT.
        Assert.InRange(ends, 8, 10);
        Assert.Equal(SftpTransferFace.Pattern(Length), folder.Read("file"));
        Assert.Equal(["file"], folder.Names);
    }

    // As a process leaves it that was killed before its first byte.
    [Fact(Timeout = 30_000)]
    public async Task An_empty_file_of_an_earlier_download_is_filled()
    {
        using var folder = new SftpTransferFolder();
        var files = new SftpPeerFiles();
        files.AddPattern("file", Length);
        folder.Write(await LeaveAsync(files, folder, 5), []);
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        Assert.Equal(new SftpTransferResult { Length = Length }, await DownloadAsync(pair, folder));
        Assert.Equal(SftpTransferFace.Pattern(Length), folder.Read("file"));
        Assert.Equal(["file"], folder.Names);
    }

    // A file without a byte is of no use to anybody.
    [Fact(Timeout = 30_000)]
    public async Task A_download_that_got_nothing_leaves_nothing()
    {
        using var folder = new SftpTransferFolder();
        var files = new SftpPeerFiles();
        files.AddPattern("file", Length);
        var options = new SftpServerPeerOptions { Script = SftpTransferFace.CutAt(4, isDone: false, SftpTransferFace.Die) };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        await Assert.ThrowsAsync<RemoteConnectionException>(() => DownloadAsync(pair, folder));
        Assert.Empty(folder.Names);
    }

    // The name of what was left says whose it is, and yet somebody may have changed it. A link under that name would lead the
    // bytes to wherever a stranger likes, even one with the right beginning.
    [Theory(Timeout = 30_000)]
    [InlineData("another byte", "it does not end with what its source has there")]
    [InlineData("more bytes", "it is longer than its source")]
    [InlineData("a link", "it is a link")]
    public async Task What_does_not_belong_to_the_file_is_not_gone_on_with(string change, string reason)
    {
        using var folder = new SftpTransferFolder();
        var files = new SftpPeerFiles();
        files.AddPattern("file", Length);
        string partial = await LeaveAsync(files, folder, 6);
        byte[] kept = folder.Read(partial);
        switch (change)
        {
            case "another byte":
                byte[] changed = [.. kept];
                changed[^1] ^= 1;
                folder.Write(partial, changed);
                break;
            case "more bytes":
                folder.Write(partial, SftpTransferFace.Pattern(Length + 1));
                break;
            default:
                File.Move(folder.At(partial), folder.At("precious"));
                folder.AddLink(partial, "precious");
                break;
        }

        var logger = new RecordingLogger();
        await using SftpPair pair = await SftpPair.OpenAsync(files, settings: SftpFace.Settings(logger));
        SftpTransferResult result = await DownloadAsync(pair, folder);
        Assert.Equal(new SftpTransferResult { Length = Length }, result);
        Assert.Equal(SftpTransferFace.Pattern(Length), folder.Read("file"));
        Assert.Contains(logger.Lines, line => line.EndsWith($"\" is not used: {reason}.", StringComparison.Ordinal));
        if (change == "a link")
        {
            Assert.Equal(["file", "precious"], folder.Names);
            Assert.Equal(kept, folder.Read("precious"));
        }
        else
        {
            Assert.Equal(["file"], folder.Names);
        }
    }

    // What was left of one file is never met by another one: a later version, one of another length, the same for another name,
    // and the same path on another server.
    [Theory(Timeout = 30_000)]
    [InlineData("later")]
    [InlineData("longer")]
    [InlineData("elsewhere")]
    [InlineData("from another server")]
    public async Task What_was_left_of_another_file_is_not_looked_at(string change)
    {
        using var folder = new SftpTransferFolder();
        var files = new SftpPeerFiles();
        files.AddFile("file", SftpTransferFace.Pattern(Length), time: SftpTransferFace.Time);
        string partial = await LeaveAsync(files, folder, 6);
        byte[] kept = folder.Read(partial);
        int length = change == "longer" ? Length + 1 : Length;
        DateTimeOffset time = SftpTransferFace.Time.AddSeconds(change == "later" ? 1 : 0);
        files.AddFile("file", SftpTransferFace.Pattern(length), time: time);
        string name = change == "elsewhere" ? "other" : "file";
        SftpSessionSettings settings = SftpFace.Settings();
        if (change == "from another server")
        {
            settings = settings with { Endpoint = new RemoteEndpoint("other.test", 22) };
        }

        await using SftpPair pair = await SftpPair.OpenAsync(files, settings: settings);
        SftpTransferResult result = await pair.Client.DownloadFileAsync(
            "file",
            folder.At(name),
            SftpTransferFace.Resuming,
            cancellationToken: Token
        );
        Assert.Equal(new SftpTransferResult { Length = length }, result);
        Assert.Equal(SftpTransferFace.Pattern(length), folder.Read(name));
        Assert.Equal(partial, folder.Partial);
        Assert.Equal(kept, folder.Read(partial));
    }

    // Without a time nobody can tell one version from the next, and some servers give all files the time 0.
    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Without_a_time_nothing_is_kept(bool hasTimeZero)
    {
        using var folder = new SftpTransferFolder();
        var files = new SftpPeerFiles();
        files.AddPattern("file", Length);
        DateTimeOffset? time = hasTimeZero ? DateTimeOffset.UnixEpoch : null;
        Func<SftpPeerRequest, SftpPeerAnswer?> cut = SftpTransferFace.CutAt(6, isDone: false, SftpTransferFace.Die);
        var options = new SftpServerPeerOptions
        {
            Script = request =>
                cut(request)
                ?? (
                    request.Type is SftpMessageType.Stat or SftpMessageType.FStat
                        ? request.Show(files.Find("file")! with { LastAccessTime = time, LastWriteTime = time })
                        : null
                ),
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        await Assert.ThrowsAsync<RemoteConnectionException>(() => DownloadAsync(pair, folder));
        Assert.Empty(folder.Names);
    }

    // Another transfer fills it at this moment. On Unix a file goes on without its name, so deleting this one here would let the
    // other transfer rename the new one, half written, over the target.
    [Fact(Timeout = 30_000)]
    public async Task What_somebody_else_is_writing_is_left_alone()
    {
        using var folder = new SftpTransferFolder();
        var files = new SftpPeerFiles();
        files.AddPattern("file", Length);
        string partial = await LeaveAsync(files, folder, 6);
        byte[] kept = folder.Read(partial);
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        using (File.Open(folder.At(partial), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await Assert.ThrowsAsync<IOException>(() => DownloadAsync(pair, folder));
        }

        Assert.Equal([partial], folder.Names);
        Assert.Equal(kept, folder.Read(partial));
        Assert.Equal(2 * Piece, (await DownloadAsync(pair, folder)).ResumedFrom);
    }

    // Both go by the same name for the unfinished file. Two that wrote it would leave a mixture, or rename it from under each
    // other.
    [Fact(Timeout = 30_000)]
    public async Task A_second_download_to_the_same_place_fails_and_the_first_one_comes_to_its_end()
    {
        using var folder = new SftpTransferFolder();
        var files = new SftpPeerFiles();
        files.AddPattern("file", Length);
        var isReading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new SftpServerPeerOptions
        {
            Script = request =>
                request.Type == SftpMessageType.Read && isReading.TrySetResult() ? PipelineRig.Held(request, held.Task) : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        Task<SftpTransferResult> first = DownloadAsync(pair, folder);
        await isReading.Task.WaitAsync(Token);
        await Assert.ThrowsAsync<IOException>(() => DownloadAsync(pair, folder));
        Assert.Equal([folder.Partial], folder.Names);
        held.SetResult();
        Assert.Equal(new SftpTransferResult { Length = Length }, await first);
        Assert.Equal(SftpTransferFace.Pattern(Length), folder.Read("file"));
        Assert.Equal(["file"], folder.Names);
    }

    // Since then somebody has put a file under the name that fewer people may read. What is left of the download is closed to the
    // others before the next byte comes.
    [Fact(Timeout = 30_000)]
    public async Task What_is_gone_on_with_is_open_to_nobody_who_may_not_read_its_end()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no permission bits.");
        using var folder = new SftpTransferFolder();
        var files = new SftpPeerFiles();
        files.AddPattern("file", Length);
        string partial = await LeaveAsync(files, folder, 6);
        folder.SetBits(partial, "644");
        folder.Write("file", "old"u8);
        folder.SetBits("file", "600");
        List<UnixFileMode> seen = [];
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type == SftpMessageType.Read)
                {
                    seen.Add(folder.BitsOf(partial));
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        Assert.Equal(2 * Piece, (await DownloadAsync(pair, folder)).ResumedFrom);
        Assert.All(seen, static bits => Assert.Equal(SftpTransferFace.Mode("600"), bits));
        Assert.Equal(SftpTransferFace.Mode("600"), folder.BitsOf("file"));
    }

    // A download that has all its bytes and cannot have the name leaves the finished file, whose bits may not let even its owner
    // write. Here something has the name that no file replaces, until somebody takes it away.
    [Fact(Timeout = 30_000)]
    public async Task What_could_not_get_its_name_gets_it_from_the_next_call()
    {
        using var folder = new SftpTransferFolder();
        var files = new SftpPeerFiles();
        files.AddFile("file", SftpTransferFace.Pattern(Length), SftpTransferFace.Mode("444"));
        bool isInTheWay = true;
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type == SftpMessageType.Read && isInTheWay)
                {
                    Directory.CreateDirectory(folder.At("file"));
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        Assert.NotNull(await Record.ExceptionAsync(() => DownloadAsync(pair, folder)));
        string? partial = folder.Partial;
        Assert.NotNull(partial);
        Assert.Equal(SftpTransferFace.Pattern(Length), folder.Read(partial));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.None, folder.BitsOf(partial) & UnixFileMode.UserWrite);
        }

        isInTheWay = false;
        Directory.Delete(folder.At("file"));
        SftpTransferResult result = await DownloadAsync(pair, folder);
        Assert.Equal(new SftpTransferResult { Length = Length, ResumedFrom = Length }, result);
        Assert.Equal(["file"], folder.Names);
        Assert.Equal(SftpTransferFace.Pattern(Length), folder.Read("file"));
    }

    private static Task<SftpTransferResult> DownloadAsync(SftpPair pair, SftpTransferFolder folder) =>
        DownloadAsync(pair, folder, Token);

    private static Task<SftpTransferResult> DownloadAsync(
        SftpPair pair,
        SftpTransferFolder folder,
        CancellationToken cancellationToken
    ) =>
        pair.Client.DownloadFileAsync("file", folder.At("file"), SftpTransferFace.Resuming, cancellationToken: cancellationToken);

    // The name of what a download leaves whose line goes dead at the request with this number: STAT, OPEN and FSTAT, then the
    // READs, one for each piece and one behind the end, and an FSTAT.
    private static async Task<string> LeaveAsync(SftpPeerFiles files, SftpTransferFolder folder, int request)
    {
        var options = new SftpServerPeerOptions { Script = SftpTransferFace.CutAt(request, isDone: false, SftpTransferFace.Die) };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        await Assert.ThrowsAsync<RemoteConnectionException>(() => DownloadAsync(pair, folder));
        string? partial = folder.Partial;
        Assert.NotNull(partial);
        return partial;
    }
}

// Uploads that go on where an earlier call was ended. A server may carry out what it was sent in any order, so of an unfinished
// file nobody knows more than this: what lies four mebibytes before its end was acknowledged.
internal sealed class SftpUploadResumeTests
{
    private const int Piece = SftpTransferFace.Piece;

    // How far before the end of an unfinished file an upload goes on, and the most that it has under way without an answer.
    private const int KeptBack = 4 * 1024 * 1024;

    // How much of what is there is held against the source.
    private const int Compared = 256 * 1024;

    // The source, and how much of it an earlier upload has left: enough to go back, to compare and to have something in front.
    private const int Length = (20 * Piece) + 17;
    private const int Kept = 18 * Piece;

    private static readonly byte[] Content = SftpTransferFace.Pattern(Length);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The line goes dead, the caller changes his mind, the disk is full.
    [Theory(Timeout = 30_000)]
    [InlineData("cut", Kept)]
    [InlineData("cancelled", Kept + Piece)]
    [InlineData("refused", Kept)]
    public async Task An_upload_goes_on_four_mebibytes_before_the_end_of_an_earlier_one(string how, int kept)
    {
        using var folder = new SftpTransferFolder();
        string source = folder.Write("source", Content);
        var files = new SftpPeerFiles();
        files.AddFile("target", "old"u8);
        string partial = await LeaveAsync(files, source, Kept, how);
        Assert.Equal("old"u8, files.Read("target"));
        Assert.Equal(Content[..kept], files.Read(partial));

        var logger = new RecordingLogger();
        await using SftpPair pair = await SftpPair.OpenAsync(files, settings: SftpFace.Settings(logger));
        SftpTransferResult result = await UploadAsync(pair, source);
        int from = kept - KeptBack;
        Assert.Equal(new SftpTransferResult { Length = Length, ResumedFrom = from }, result);
        Assert.Equal(Content, files.Read("target"));
        Assert.Equal(["/home/user/target"], files.Paths);
        Assert.Contains(logger.Lines, line => line.EndsWith($" s, resumed from {from}.", StringComparison.Ordinal));

        // It reads the end of what it goes on with, and sends nothing in front of that again.
        Assert.Equal(from - Compared, pair.Sent(SftpMessageType.Read).Min(static read => read.Offset));
        Assert.Equal(from, pair.Sent(SftpMessageType.Write).Min(static write => write.Offset));
        await pair.SettleAsync();
    }

    // One WRITE was never done, and all that came behind it were, so there are zeros where it belongs. However wide the window of
    // a fast line is, an upload that can be resumed goes no further than the next one goes back.
    [Fact(Timeout = 30_000)]
    public async Task A_hole_that_a_server_has_left_is_filled()
    {
        const int Hole = 3 * Piece;

        // Sixteen pieces make less than four mebibytes, and seventeen make more.
        const int End = Hole + (16 * Piece);
        using var folder = new SftpTransferFolder();
        string source = folder.Write("source", Content);
        var files = new SftpPeerFiles();
        var options = new SftpServerPeerOptions
        {
            // Silence.
            Script = static request => request is { Type: SftpMessageType.Write, Offset: Hole } ? new SftpPeerAnswer() : null,
        };
        await using (SftpPair silent = await SftpPair.OpenAsync(files, options, StandingStill()))
        {
            Task<SftpTransferResult> upload = UploadWideAsync(silent, source);
            while (files.Partials() is not [string partial] || (files.Find(partial)?.Length ?? 0) < End)
            {
                await Task.Delay(1, Token);
            }

            // Time for one more, if it sent one.
            for (int turn = 0; turn < 3; turn++)
            {
                await silent.Client.GetRealPathAsync(".", Token);
                await Task.Delay(1, Token);
            }

            silent.Peer.End(new RemoteConnectionException("The cable was cut.", isTransient: true));
            await Assert.ThrowsAsync<RemoteConnectionException>(() => upload);
        }

        byte[] left = files.Read(Assert.Single(files.Partials()));
        Assert.Equal(End, left.Length);
        Assert.Equal(new byte[Piece], left[Hole..(Hole + Piece)]);
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        SftpTransferResult result = await UploadAsync(pair, source);
        Assert.Equal(new SftpTransferResult { Length = Length, ResumedFrom = End - KeptBack }, result);
        Assert.InRange(result.ResumedFrom, 1, Hole);
        Assert.Equal(Content, files.Read("target"));
    }

    // Each time the server has done something else of what was under way, as far apart as the upload lets it, and what it had not
    // done when it died it never does.
    [Fact(Timeout = 60_000)]
    public async Task However_often_a_server_dies_the_file_is_right_in_the_end()
    {
        const int Far = 3 * 1024 * 1024;
        var random = new Random(34);
        int farHoles = 0;
        int resumed = 0;
        for (int run = 0; run < 3; run++)
        {
            byte[] content = SftpTransferFace.Pattern(random.Next(6_000_000, 8_000_000));
            using var folder = new SftpTransferFolder();
            string source = folder.Write("source", content);
            var files = new SftpPeerFiles();
            files.AddFile("target", "old"u8);
            SftpTransferResult? result = null;
            for (int death = 1; result is null; death++)
            {
                int most = death > 5 ? int.MaxValue : random.Next(20, 120);
                result = await TryUploadAsync(files, source, new DisorderlyServer(random, content.Length, most));
                if (result is null)
                {
                    Assert.Equal("old"u8, files.Read("target"));
                    byte[] left = files.Read(Assert.Single(files.Partials()));
                    int right = left.AsSpan().CommonPrefixLength(content);
                    farHoles += left.Length - right > Far ? 1 : 0;
                }
                else
                {
                    resumed += result.ResumedFrom > 0 ? 1 : 0;
                }
            }

            Assert.Equal(content.Length, result.Length);
            Assert.Equal(content, files.Read("target"));
            Assert.Equal(["/home/user/target"], files.Paths);
        }

        // The numbers are the same in every run. Without them this would show nothing.
        Assert.InRange(farHoles, 1, 15);
        Assert.Equal(3, resumed);
    }

    // Whatever an upload is about when it is cancelled, what an earlier one has left is there for the next one.
    [Fact(Timeout = 60_000)]
    public async Task Wherever_an_upload_is_cancelled_that_goes_on_with_another_nothing_is_lost()
    {
        using var folder = new SftpTransferFolder();
        string source = folder.Write("source", Content);
        var files = new SftpPeerFiles();
        string partial = await PlantAsync(files, source, Kept);
        long kept = Kept;
        int cancelled = 0;
        while (true)
        {
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var options = new SftpServerPeerOptions
            {
                Script = SftpTransferFace.CutAt(cancelled + 1, isDone: false, cancel.Cancel),
            };
            await using SftpPair pair = await SftpPair.OpenAsync(files, options);
            Exception? ended = await Record.ExceptionAsync(() => UploadAsync(pair, source, cancel.Token));
            if (ended is null)
            {
                break;
            }

            cancelled++;
            Assert.IsAssignableFrom<OperationCanceledException>(ended);
            await pair.SettleAsync();
            Assert.Equal([partial], files.Paths);
            long length = files.Find(partial)?.Length ?? 0;
            Assert.InRange(length, kept, Length);
            kept = length;
        }

        // Two LSTATs, OPEN, FSTAT and three READs, one byte, about seventeen WRITEs, CLOSE and STAT.
        Assert.InRange(cancelled, 22, 32);
        Assert.Equal(Content, files.Read("target"));
        Assert.Equal(["/home/user/target"], files.Paths);
    }

    // Under the name of an unfinished file there is something that is none, or not of this source, or the server does not let
    // anybody go on with it. It is taken away, for it would be in the way of every later call, and the upload begins anew.
    [Theory(Timeout = 30_000)]
    [InlineData("a link", "it is no regular file")]
    [InlineData("a directory", "it is no regular file")]
    [InlineData("more bytes", "it is longer than its source")]
    [InlineData("few bytes", "too little of it is known to be right")]
    [InlineData("another byte", "it does not go with what its source has there")]
    [InlineData("no length", "the server does not say how long it is")]
    [InlineData("nobody may read", "the server refused a request for it with the code 3")]
    [InlineData("nobody may write in its middle", "the server refused a request for it with the code 4")]
    public async Task What_cannot_be_gone_on_with_is_begun_anew(string change, string reason)
    {
        using var folder = new SftpTransferFolder();
        string source = folder.Write("source", Content);
        var files = new SftpPeerFiles();
        string partial = await PlantAsync(files, source, Kept);
        switch (change)
        {
            case "a link":
                // It leads to the very bytes that should be there, and they are somebody else's.
                files.Remove(partial);
                files.AddPattern("precious", Kept);
                files.AddLink(partial, "precious");
                break;
            case "a directory":
                files.Remove(partial);
                files.AddDirectory(partial);
                break;
            case "more bytes":
                files.AddPattern(partial, Length + 1);
                break;
            case "few bytes":
                files.AddPattern(partial, KeptBack);
                break;
            case "another byte":
                byte[] changed = Content[..Kept];
                changed[Kept - KeptBack - 1] ^= 1;
                files.AddFile(partial, changed);
                break;
        }

        var options = new SftpServerPeerOptions
        {
            Script = request =>
                change switch
                {
                    "no length" when request.Type == SftpMessageType.FStat => request.Show(new SftpAttributes()),
                    "nobody may read" when request.Type == SftpMessageType.Open && request.Flags.HasFlag(SftpOpenFlags.Read) =>
                        request.Refuse(SftpError.PermissionDenied),
                    "nobody may write in its middle" when request is { Type: SftpMessageType.Write, Length: 1 } => request.Refuse(
                        SftpError.Failure
                    ),
                    _ => null,
                },
        };
        var logger = new RecordingLogger();
        await using SftpPair pair = await SftpPair.OpenAsync(files, options, SftpFace.Settings(logger));
        SftpTransferResult result = await UploadAsync(pair, source);
        Assert.Equal(new SftpTransferResult { Length = Length }, result);
        Assert.Equal(Content, files.Read("target"));
        Assert.Contains(logger.Lines, line => line.EndsWith($"\" is not used: {reason}.", StringComparison.Ordinal));
        switch (change)
        {
            case "a link":
                Assert.Equal(["/home/user/precious", "/home/user/target"], files.Paths);
                Assert.Equal(Content[..Kept], files.Read("precious"));
                break;
            case "a directory":
                // What deletes a file does not take it away, so the new one had another name.
                Assert.Equal(["/home/user/target", partial], files.Paths);
                break;
            default:
                Assert.Equal(["/home/user/target"], files.Paths);
                break;
        }

        await pair.SettleAsync();
    }

    // A later version, one of another length, the same for another name, and the same path on another server.
    [Theory(Timeout = 30_000)]
    [InlineData("later")]
    [InlineData("longer")]
    [InlineData("elsewhere")]
    [InlineData("to another server")]
    public async Task What_was_left_of_another_file_is_not_looked_at(string change)
    {
        using var folder = new SftpTransferFolder();
        string source = folder.Write("source", "new"u8);
        File.SetLastWriteTimeUtc(source, SftpTransferFace.Time.UtcDateTime);
        var files = new SftpPeerFiles();
        string partial = await LeaveAsync(files, source, 0, "cut");
        byte[] content = change == "longer" ? "newer"u8.ToArray() : "new"u8.ToArray();
        folder.Write("source", content);
        File.SetLastWriteTimeUtc(source, SftpTransferFace.Time.UtcDateTime.AddSeconds(change == "later" ? 1 : 0));
        string target = change == "elsewhere" ? "other" : "target";
        SftpSessionSettings settings = SftpFace.Settings();
        if (change == "to another server")
        {
            settings = settings with { Endpoint = new RemoteEndpoint("other.test", 22) };
        }

        await using SftpPair pair = await SftpPair.OpenAsync(files, settings: settings);
        await pair.Client.UploadFileAsync(source, target, SftpTransferFace.Resuming, cancellationToken: Token);
        Assert.Equal(content, files.Read(target));
        Assert.Equal([partial], files.Partials());
        string name = SftpPath.GetFileName(partial);
        Assert.DoesNotContain(pair.Asked, asked => asked.Contains(name, StringComparison.Ordinal));
    }

    // Without a time nobody can tell one version from the next, so each call has a name of its own, and what it has not finished
    // goes away.
    [Theory(Timeout = 30_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Only_of_a_source_with_a_time_anything_is_kept(bool hasTime)
    {
        using var folder = new SftpTransferFolder();
        string source = folder.Write("source", Content.AsSpan(0, 2 * Piece));
        File.SetLastWriteTimeUtc(source, hasTime ? SftpTransferFace.Time.UtcDateTime : DateTime.UnixEpoch);
        var files = new SftpPeerFiles();
        List<string?> opened = [];
        for (int call = 0; call < 2; call++)
        {
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var options = new SftpServerPeerOptions
            {
                Script = request =>
                {
                    if (request is { Type: SftpMessageType.Write, Offset: Piece })
                    {
                        cancel.Cancel();
                    }

                    return null;
                },
            };
            await using SftpPair pair = await SftpPair.OpenAsync(files, options);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => UploadAsync(pair, source, cancel.Token));
            await pair.SettleAsync(() => files.Paths.Count == (hasTime ? 1 : 0));
            opened.AddRange(pair.Sent(SftpMessageType.Open).Select(static open => open.Path));
        }

        Assert.Equal(hasTime, opened[0] == opened[^1]);
    }

    // When the disk fails at the end, what was acknowledged long before may be lost as well. And a file that has not the length
    // that it should have is not what was sent.
    [Theory(Timeout = 30_000)]
    [InlineData("the first WRITE")]
    [InlineData("the CLOSE")]
    [InlineData("the flush")]
    [InlineData("the length")]
    public async Task Where_nothing_is_known_to_be_right_nothing_is_kept(string fault)
    {
        using var folder = new SftpTransferFolder();
        string source = folder.Write("source", "new"u8);
        var files = new SftpPeerFiles();
        files.AddFile("target", "old"u8);
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                switch (fault)
                {
                    case "the CLOSE" when request.Type == SftpMessageType.Close:
                        request.Serve();
                        return request.Refuse(SftpError.Failure);
                    case "the first WRITE" when request.Type == SftpMessageType.Write:
                    case "the flush" when request.Extension == "fsync@openssh.com":
                        return request.Refuse(SftpError.Failure);
                    case "the length" when request.Type == SftpMessageType.Stat:
                        return request.Show(new SftpAttributes { Length = 2 });
                    default:
                        return null;
                }
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        var resuming = new SftpTransferOptions { Resume = true, FlushToDisk = true };
        await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.UploadFileAsync(source, "target", resuming, cancellationToken: Token)
        );
        await pair.SettleAsync(() => files.Paths.Count == 1);
        Assert.Equal("old"u8, files.Read("target"));
    }

    // Since then somebody has put a file under the name that fewer people may read. What is left of the upload is closed to the
    // others before the next byte comes.
    [Fact(Timeout = 30_000)]
    public async Task What_is_gone_on_with_is_open_to_nobody_who_may_not_read_its_end()
    {
        using var folder = new SftpTransferFolder();
        string source = folder.Write("source", Content);
        var files = new SftpPeerFiles();
        string partial = await PlantAsync(files, source, Kept);
        files.AddFile("target", "old"u8, SftpTransferFace.Mode("600"));
        List<UnixFileMode?> seen = [];
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                // All but the one byte that shows whether it may write there, and that was there before.
                if (request is { Type: SftpMessageType.Write, Length: > 1 })
                {
                    seen.Add(files.Find(partial)?.Permissions);
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        Assert.Equal(Kept - KeptBack, (await UploadAsync(pair, source)).ResumedFrom);
        Assert.All(seen, static bits => Assert.Equal(SftpTransferFace.Mode("600"), bits));
        Assert.Equal(SftpTransferFace.Mode("600"), files.Find("target")?.Permissions);
    }

    // An upload that has all its bytes and cannot have the name leaves the finished file, whose bits may not let even its owner
    // write.
    [Fact(Timeout = 30_000)]
    public async Task What_could_not_get_its_name_gets_it_from_the_next_call()
    {
        using var folder = new SftpTransferFolder();
        string source = folder.Write("source", Content);
        var files = new SftpPeerFiles();
        files.AddFile("target", "old"u8, SftpTransferFace.Mode("444"));
        var options = new SftpServerPeerOptions
        {
            Script = static request =>
                request.Type == SftpMessageType.Rename || request.Extension == "posix-rename@openssh.com"
                    ? request.Refuse(SftpError.PermissionDenied)
                    : null,
        };
        await using (SftpPair refusing = await SftpPair.OpenAsync(files, options))
        {
            await Assert.ThrowsAsync<SftpException>(() => UploadAsync(refusing, source));
        }

        Assert.Equal(SftpTransferFace.Mode("444"), files.Find(Assert.Single(files.Partials()))?.Permissions);
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        SftpTransferResult result = await UploadAsync(pair, source);
        Assert.Equal(new SftpTransferResult { Length = Length, ResumedFrom = Length - KeptBack }, result);
        Assert.Equal(["/home/user/target"], files.Paths);
        Assert.Equal(Content, files.Read("target"));
        Assert.Equal(SftpTransferFace.Mode("444"), files.Find("target")?.Permissions);
    }

    // The source is cut while the upload goes on with what is longer than the source is now. The rest of that would stand behind
    // the new end.
    [Fact(Timeout = 30_000)]
    public async Task A_source_that_shrinks_leaves_nothing_of_the_longer_file()
    {
        const int From = Length - KeptBack;
        const int Shrunk = From + 1_000;
        using var folder = new SftpTransferFolder();
        string source = folder.Write("source", Content);
        var files = new SftpPeerFiles();
        await PlantAsync(files, source, Length);
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                // The one byte that shows whether it may write there.
                if (request is { Type: SftpMessageType.Write, Length: 1 })
                {
                    using FileStream file = File.Open(source, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
                    file.SetLength(Shrunk);
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpTransferResult result = await UploadAsync(pair, source);
        Assert.Equal(
            new SftpTransferResult
            {
                Length = Shrunk,
                ResumedFrom = From,
                SourceChanged = true,
            },
            result
        );
        Assert.Equal(Content[..Shrunk], files.Read("target"));
    }

    private static Task<SftpTransferResult> UploadAsync(SftpPair pair, string source) => UploadAsync(pair, source, Token);

    private static Task<SftpTransferResult> UploadAsync(SftpPair pair, string source, CancellationToken cancellationToken) =>
        pair.Client.UploadFileAsync(source, "target", SftpTransferFace.Resuming, cancellationToken: cancellationToken);

    // As UploadAsync, in a window that is as wide as it gets, which takes a long transfer on a fast line, or a clock that stands
    // still.
    private static async Task<SftpTransferResult> UploadWideAsync(SftpPair pair, string source)
    {
        var window = new SftpWindow(pair.Client.Session);
        for (int doubling = 0; doubling < 4; doubling++)
        {
            int all = (int)window.Size;
            Assert.True(window.TryTake(all), "Somebody else holds room in the window.");
            Assert.False(window.TryTake(1), "The window has more room than it says.");
            window.Give(all);
        }

        Assert.Equal(RemoteLimits.Default.MaxTransferWindow, window.Size);
        var meter = new SftpProgressMeter(progress: null, TimeProvider.System);
        var context = new SftpTransferContext(pair.Client, SftpTransferFace.Resuming, window, meter);
        SftpTransferResult? result = await SftpUpload.RunAsync(context, source, "target", isNew: false, Token);
        Assert.NotNull(result);
        return result;
    }

    // Null when the server has died.
    private static async Task<SftpTransferResult?> TryUploadAsync(SftpPeerFiles files, string source, DisorderlyServer server)
    {
        var options = new SftpServerPeerOptions { Script = server.Answer };
        RemoteLimits limits = RemoteLimits.Default with { MaxSftpMessageLength = 34_000 };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options, StandingStill(limits));
        try
        {
            return await UploadWideAsync(pair, source);
        }
        catch (RemoteConnectionException)
        {
            return null;
        }
    }

    private static SftpSessionSettings StandingStill(RemoteLimits? limits = null) =>
        SftpFace.Settings(limits: limits) with
        {
            Time = new ManualClock(),
        };

    // The path of what an upload leaves that is ended at the WRITE for this offset.
    private static async Task<string> LeaveAsync(SftpPeerFiles files, string source, int offset, string how)
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type != SftpMessageType.Write || request.Offset != offset)
                {
                    return null;
                }

                switch (how)
                {
                    case "refused":
                        return request.Refuse(SftpError.Failure, "No space left on device");
                    case "cancelled":
                        cancel.Cancel();
                        return null;
                    default:
                        SftpTransferFace.Die();
                        return null;
                }
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        Assert.NotNull(await Record.ExceptionAsync(() => UploadAsync(pair, source, cancel.Token)));
        if (how != "cut")
        {
            await pair.SettleAsync();
        }

        return Assert.Single(files.Partials());
    }

    // As if an earlier upload had left so many bytes of the source.
    private static async Task<string> PlantAsync(SftpPeerFiles files, string source, int length)
    {
        string partial = await LeaveAsync(files, source, 0, "cut");
        files.AddPattern(partial, length);
        return partial;
    }

    // Does what it is asked to write in an order of its own, and dies when it has done so many. A WRITE waits at the longest until
    // the upload sends nothing more without its answer.
    private sealed class DisorderlyServer(Random random, int length, int most)
    {
        private readonly List<SftpPeerRequest> _waiting = [];
        private int _left = most;

        public SftpPeerAnswer? Answer(SftpPeerRequest request)
        {
            bool isLast = request.Offset + request.Length == length;
            if (request.Type != SftpMessageType.Write || (request.Length == 1 && !isLast))
            {
                // Among them the one byte that shows whether the upload may write there: nothing else comes before its answer.
                return null;
            }

            _waiting.Add(request);
            List<ReadOnlyMemory<byte>> answers = [];
            while (_waiting.Count > 0)
            {
                // With the next WRITE there would be too much without an answer.
                bool isDue = request.Offset + (2 * request.Length) - _waiting[0].Offset > KeptBack;
                if (!isLast && !isDue && random.Next(10) >= 3)
                {
                    break;
                }

                int index = isDue ? 0 : random.Next(_waiting.Count);
                SftpPeerRequest next = _waiting[index];
                _waiting.RemoveAt(index);
                if (--_left < 0)
                {
                    SftpTransferFace.Die();
                }

                answers.Add(next.Serve());
            }

            return new SftpPeerAnswer(answers);
        }
    }
}
