using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Sftp.Transfers;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sftp;

[CollectionDefinition("SftpTransferAllocations", DisableParallelization = true)]
public sealed class SftpTransferAllocationsDefinition;

// The counter is that of the whole process, so nothing else may run meanwhile.
[Collection("SftpTransferAllocations")]
public sealed class SftpAllocationTests(ITestOutputHelper output)
{
    private const int Mebibyte = 1024 * 1024;

    // The buffers are used again and again, however large a file is. What a transfer takes is as much as its window holds, and how
    // wide that one grows depends on the machine here, so it ends at 4 MiB.
    [Fact(Timeout = 60_000)]
    public async Task Moving_256_MiB_allocates_less_than_16()
    {
        const long Length = 128 * Mebibyte;
        CancellationToken token = TestContext.Current.CancellationToken;
        var files = new SftpPeerFiles();
        files.AddPattern("file", Length);
        await using SftpPair pair = await SftpPair.OpenAsync(
            files,
            new SftpServerPeerOptions { KeepsNothing = true },
            SftpFace.Settings(limits: new RemoteLimits { MaxTransferWindow = 4 * Mebibyte })
        );
        using var source = new SftpPatternStream(Length);

        long before = GC.GetTotalAllocatedBytes(precise: true);
        SftpTransferResult down = await pair.Client.DownloadFileAsync("file", Stream.Null, cancellationToken: token);
        SftpTransferResult up = await pair.Client.UploadFileAsync(source, "target", cancellationToken: token);
        long allocated = GC.GetTotalAllocatedBytes(precise: true) - before;

        output.WriteLine($"{allocated} bytes were allocated.");
        Assert.Equal((Length, Length), (down.Length, up.Length));
        Assert.InRange(allocated, 1, 16 * Mebibyte);
    }
}

// The files of a tree share one window. Room that one of them does not give back is what the others wait for, and for good when
// it waits as well.
internal sealed class SftpSharedWindowTests
{
    private const int Piece = SftpTransferFace.Piece;

    // Two whole pieces fit into it, and no third one.
    private const int Window = 600_000;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory(Timeout = 60_000)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(8, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(8, true)]
    public async Task Downloads_beside_one_another_all_come_to_their_end(int count, bool isRandom)
    {
        // Behind a short answer smaller pieces are asked for, so with random lengths a file takes many requests.
        int length = isRandom ? 30_001 : 1_000_001;
        var random = new Random(count);
        var files = new SftpPeerFiles();
        files.AddPattern("file", length);
        var options = new SftpServerPeerOptions
        {
            Habits = SftpServerHabits.ShortAnswers,
            OwnLoop = true,
            Script = request => isRandom && request.Type == SftpMessageType.Read ? PipelineRig.Cut(request, random) : null,
        };
        await using SftpPair pair = await OpenAsync(files, options, Window);
        SftpTransferContext context = ContextOf(pair);
        SftpTransferResult[] results = await Task.WhenAll(Enumerable.Range(0, count).Select(_ => DownloadAsync()));
        Assert.All(results, result => Assert.Equal(new SftpTransferResult { Length = length }, result));
        Assert.InRange(pair.Peer.MostInFlight, 1, Window);
        await pair.SettleAsync(() => IsFree(context.Window));

        async Task<SftpTransferResult> DownloadAsync()
        {
            using var destination = new SftpPatternStream(length);
            return await SftpDownload.RunAsync(context, "file", destination, Token);
        }
    }

    // The server holds each WRITE against the pattern.
    [Theory(Timeout = 60_000)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(8)]
    public async Task Uploads_beside_one_another_all_come_to_their_end(int count)
    {
        const int Length = 1_000_001;
        var options = new SftpServerPeerOptions
        {
            Habits = SftpServerHabits.WritesInParallel | SftpServerHabits.AnswersOvertake,
            KeepsNothing = true,
        };
        await using SftpPair pair = await OpenAsync(new SftpPeerFiles(), options, Window);
        SftpTransferContext context = ContextOf(pair);
        SftpTransferResult?[] results = await Task.WhenAll(Enumerable.Range(0, count).Select(UploadAsync));
        Assert.All(results, static result => Assert.Equal(new SftpTransferResult { Length = Length }, result));
        Assert.InRange(pair.Peer.MostInFlight, 1, Window);
        await pair.SettleAsync(() => IsFree(context.Window));

        async Task<SftpTransferResult?> UploadAsync(int index)
        {
            using var source = new SftpPatternStream(Length);
            return await SftpUpload.RunAsync(context, source, $"target{index}", Token);
        }
    }

    // Requests are still open when a file comes to such an end, and nobody waits for their answers. Their room has to come back
    // with them all the same.
    [Theory(Timeout = 30_000)]
    [InlineData(false, "cancelled")]
    [InlineData(false, "broken")]
    [InlineData(false, "refused")]
    [InlineData(true, "cancelled")]
    [InlineData(true, "broken")]
    public async Task However_a_file_ends_its_room_comes_back(bool isUpload, string how)
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);

        // The end comes with the fourth piece, which a download has got by then and an upload has not sent yet.
        SftpMessageType moves = isUpload ? SftpMessageType.Write : SftpMessageType.Read;
        long open = isUpload ? 2 * Piece : 4 * Piece;
        var files = new SftpPeerFiles();
        files.AddPattern("file", 10 * Piece);
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type != moves || request.Offset < open)
                {
                    return null;
                }

                bool isRefused = how == "refused" && request.Offset == open;
                return isRefused ? request.Refuse(SftpError.Failure) : PipelineRig.Held(request, release.Task);
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpTransferContext context = ContextOf(pair);
        using var stream = new SftpPatternStream(10 * Piece, End);
        Exception? ended = await Record.ExceptionAsync(() => MoveAsync());
        Assert.NotNull(ended);
        Assert.False(IsFree(context.Window), "Nothing was open any more.");
        release.SetResult();
        await pair.SettleAsync(() => IsFree(context.Window));

        async Task MoveAsync()
        {
            if (isUpload)
            {
                await SftpUpload.RunAsync(context, stream, "target", cancel.Token);
            }
            else
            {
                await SftpDownload.RunAsync(context, "file", stream, cancel.Token);
            }
        }

        void End(long position)
        {
            if (position == 3 * Piece && how == "cancelled")
            {
                cancel.Cancel();
            }
            else if (position == 3 * Piece && how == "broken")
            {
                throw new InvalidOperationException("The disk is gone.");
            }
        }
    }

    // A slow disk slows the server down. What has come and was not written yet counts as if it were still under way, so nothing
    // piles up on this side. A piece that is larger than the window goes alone.
    [Theory(Timeout = 30_000)]
    [InlineData(2 * 1024 * 1024)]
    [InlineData(Window)]
    [InlineData(100_000)]
    public async Task No_more_is_asked_for_beyond_what_was_written_than_the_window_holds(int window)
    {
        const int Length = 5_000_000;
        var files = new SftpPeerFiles();
        files.AddPattern("file", Length);
        await using SftpPair pair = await OpenAsync(files, new SftpServerPeerOptions(), window);
        long most = 0;
        using var destination = new SftpPatternStream(Length, Measure);
        await pair.Client.DownloadFileAsync("file", destination, cancellationToken: Token);
        Assert.InRange(most, Piece, Math.Max(window, Piece));

        void Measure(long written)
        {
            long asked = pair.Sent(SftpMessageType.Read).Sum(static read => (long)read.Length);
            most = Math.Max(most, asked - written);
        }
    }

    // The server acknowledges nothing here, so all that is read of the source stays in memory: as much as the window holds, one
    // WRITE that waits for room in it, and another one that is filled meanwhile.
    [Fact(Timeout = 30_000)]
    public async Task An_upload_reads_two_messages_more_than_its_window_holds_and_waits()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new SftpServerPeerOptions
        {
            Script = request => request.Type == SftpMessageType.Write ? PipelineRig.Held(request, release.Task) : null,
        };
        await using SftpPair pair = await OpenAsync(new SftpPeerFiles(), options, Window);
        using var source = new SftpPatternStream(10 * Piece);
        Task<SftpTransferResult> call = pair.Client.UploadFileAsync(source, "target", cancellationToken: Token);
        while (pair.Sent(SftpMessageType.Write).Length < 2 && !call.IsCompleted)
        {
            await Task.Delay(1, Token);
        }

        // Time for more, if it wants more.
        for (int turn = 0; turn < 3; turn++)
        {
            await pair.Client.GetRealPathAsync(".", Token);
            await Task.Delay(1, Token);
        }

        Assert.InRange(source.Position, 2 * Piece, Window + (2 * Piece));
        Assert.Equal(2, pair.Sent(SftpMessageType.Write).Length);
        release.SetResult();
        Assert.Equal(new SftpTransferResult { Length = 10 * Piece }, await call);
    }

    private static Task<SftpPair> OpenAsync(SftpPeerFiles files, SftpServerPeerOptions options, int window) =>
        SftpPair.OpenAsync(files, options, SftpFace.Settings(limits: new RemoteLimits { MaxTransferWindow = window }));

    // A call of its own that moves more than one file, as that for a tree does.
    private static SftpTransferContext ContextOf(SftpPair pair) =>
        new(
            pair.Client,
            SftpTransferOptions.Checked(null, isUpload: true, isStream: true),
            new SftpWindow(pair.Client.Session),
            new SftpProgressMeter(null, TimeProvider.System)
        );

    // Whether nobody holds any of it: as much as all of it fits only into an empty one.
    private static bool IsFree(SftpWindow window)
    {
        int all = (int)window.Size;
        if (!window.TryTake(all))
        {
            return false;
        }

        window.Give(all);
        return true;
    }
}
