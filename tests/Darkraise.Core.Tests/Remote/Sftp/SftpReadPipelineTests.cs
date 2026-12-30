using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Sftp.Transfers;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sftp;

// How a file is read ahead of its reader: what goes over the wire, what a server may answer, and whose the room in the window is.
public sealed class SftpReadPipelineTests
{
    private const int Piece = 4_096;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The last piece before the end is exact, and the one behind it shows that the file ends there.
    [Theory(Timeout = 30_000)]
    [InlineData(0, 3 * Piece, "0+4096 4096+4096 8192+4096 12288+4096")]
    [InlineData(0, 10_000, "0+4096 4096+4096 8192+1808 10000+4096")]
    [InlineData(0, 100, "0+100 100+4096")]
    [InlineData(5_000, 10_000, "5000+4096 9096+904 10000+4096")]
    [InlineData(10_000, 10_000, "10000+4096")]
    [InlineData(12_000, 10_000, "12000+4096")]
    public async Task Pieces_go_up_to_the_end_and_one_goes_behind_it(long offset, long end, string expected)
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(end);
        SftpHandle handle = await rig.OpenHandleAsync(SftpOpenFlags.Read);
        var window = new SftpWindow(rig.Session);
        await using var reader = new SftpReadPipeline(window, handle, offset, end, Piece, rampUp: false);

        Assert.Equal(Math.Max(offset, end), await ReadToEndAsync(reader, offset));
        Assert.Equal(expected, string.Join(' ', rig.Reads));
        PipelineRig.ExpectFree(window);
    }

    // A server without limits of its own is asked for 32 KiB, which all of them give.
    [Fact(Timeout = 30_000)]
    public async Task No_piece_is_larger_than_the_server_gives()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(
            100_000,
            new SftpServerPeerOptions { Extensions = SftpExtensions.None }
        );
        SftpHandle handle = await rig.OpenHandleAsync(SftpOpenFlags.Read);
        await using var reader = new SftpReadPipeline(new SftpWindow(rig.Session), handle, 0, 100_000, 261_120, rampUp: false);

        Assert.Equal(100_000, await ReadToEndAsync(reader, 0));
        Assert.Equal("0+32768 32768+32768 65536+32768 98304+1696 100000+32768", string.Join(' ', rig.Reads));
    }

    // -1 stands for no expected end. An end of 0 is none either, for that is what a server says of a file that it makes while it
    // is read. In a ramp the end is known, but the reader may stop at any time.
    [Theory(Timeout = 30_000)]
    [InlineData(-1, false)]
    [InlineData(0, false)]
    [InlineData(40 * Piece, true)]
    public async Task No_more_is_asked_ahead_than_was_read_so_far(long end, bool rampUp)
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(40 * Piece);
        SftpHandle handle = await rig.OpenHandleAsync(SftpOpenFlags.Read);
        await using var reader = new SftpReadPipeline(
            new SftpWindow(rig.Session),
            handle,
            0,
            end < 0 ? null : end,
            Piece,
            rampUp
        );
        for (long read = 0; read < 20 * Piece; read += Piece)
        {
            using SftpReply? reply = await reader.ReadAsync(Token);
            Assert.Equal(Piece, reply!.Body.Length);
            long asked = rig
                .Peer.Requests.Where(request => request.Type == SftpMessageType.Read)
                .Sum(request => (long)request.Length);
            // What was read, and as much again ahead of it.
            Assert.Equal(Math.Max(Piece, 2 * read), asked);
        }

        Assert.Equal(40 * Piece, await ReadToEndAsync(reader, 20 * Piece));
    }

    // A log has more bytes by now than the server has said, and gets others while it is read.
    [Fact(Timeout = 30_000)]
    public async Task Behind_the_expected_end_one_piece_is_asked_for_at_a_time()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(3 * Piece);
        SftpHandle handle = await rig.OpenHandleAsync(SftpOpenFlags.Read);
        await using var reader = new SftpReadPipeline(new SftpWindow(rig.Session), handle, 0, Piece, Piece, rampUp: false);
        string[] asked = new string[4];
        for (int i = 0; i < asked.Length; i++)
        {
            using SftpReply? reply = await reader.ReadAsync(Token);
            Assert.Equal(i < 3, reply is not null);
            asked[i] = string.Join(' ', rig.Reads);
        }

        Assert.Equal(
            ["0+4096 4096+4096", "0+4096 4096+4096", "0+4096 4096+4096 8192+4096", "0+4096 4096+4096 8192+4096 12288+4096"],
            asked
        );

        rig.Files.AddPattern(PipelineRig.Path, 5 * Piece);
        Assert.Equal(5 * Piece, await ReadToEndAsync(reader, 3 * Piece));
        Assert.Equal(["12288+4096", "16384+4096", "20480+4096"], rig.Reads[4..]);
    }

    [Fact(Timeout = 30_000)]
    public async Task Answers_are_handed_on_in_the_order_of_the_file()
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using PipelineRig rig = await PipelineRig.OpenAsync(4 * Piece, HoldFirst(held.Task));
        SftpHandle handle = await rig.OpenHandleAsync(SftpOpenFlags.Read);
        await using var reader = new SftpReadPipeline(new SftpWindow(rig.Session), handle, 0, 4 * Piece, Piece, rampUp: false);

        Task<SftpReply?> waiting = reader.ReadAsync(Token).AsTask();
        Assert.Equal(5, rig.Reads.Length);
        Assert.False(waiting.IsCompleted);
        held.SetResult();
        using (SftpReply? first = await waiting)
        {
            Assert.Equal(Piece, first!.Body.Length);
            Assert.True(SftpPeerFiles.IsPattern(0, first.Body.Span));
        }

        Assert.Equal(4 * Piece, await ReadToEndAsync(reader, Piece));
    }

    // So does `sftp`. The server is taken to give no more at a time, but a few bytes say nothing about that.
    [Theory(Timeout = 30_000)]
    [InlineData(1_000, 1_000)]
    [InlineData(100, 512)]
    public async Task The_rest_of_a_short_answer_is_asked_for_first_and_smaller_pieces_follow(int given, int next)
    {
        var options = new SftpServerPeerOptions
        {
            Script = request => IsReadAt(request, 0) ? PipelineRig.Part(request, given) : null,
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(4 * Piece, options);
        SftpHandle handle = await rig.OpenHandleAsync(SftpOpenFlags.Read);
        var window = new SftpWindow(rig.Session);
        await using var reader = new SftpReadPipeline(window, handle, 0, 4 * Piece, Piece, rampUp: true);

        Assert.Equal(4 * Piece, await ReadToEndAsync(reader, 0));
        string[] reads = rig.Reads;
        Assert.Equal([$"0+{Piece}", $"{given}+{Piece - given}", $"{Piece}+{next}", $"{Piece + next}+{next}"], reads[..4]);
        int[] lengths = [.. rig.Peer.Requests.Where(request => request.Offset >= Piece).Select(request => request.Length)];
        Assert.Equal(next, lengths.Max());
        PipelineRig.ExpectFree(window);
    }

    // Nothing else comes back meanwhile. To wait for room here would be to wait for one's own answer.
    [Fact(Timeout = 30_000)]
    public async Task The_rest_goes_out_in_the_room_that_the_short_answer_has()
    {
        var options = new SftpServerPeerOptions
        {
            Script = static request =>
                request.Type != SftpMessageType.Read ? null
                : request.Offset == 0 ? PipelineRig.Part(request, 1_000)
                : new SftpPeerAnswer(),
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(
            64 * Piece,
            options,
            new RemoteLimits { MaxTransferWindow = 4 * Piece }
        );
        SftpHandle handle = await rig.OpenHandleAsync(SftpOpenFlags.Read);
        var window = new SftpWindow(rig.Session);
        await using var reader = new SftpReadPipeline(window, handle, 0, 64 * Piece, Piece, rampUp: false);

        using (SftpReply? first = await reader.ReadAsync(Token))
        {
            Assert.Equal(1_000, first!.Body.Length);
            Assert.Equal("0+4096 4096+4096 8192+4096 12288+4096 1000+3096", string.Join(' ', rig.Reads));
            Assert.False(window.TryTake(1));
        }

        // Only the bytes that were used have left it.
        Assert.False(window.TryTake(1_001));
        Assert.True(window.TryTake(1_000));
        window.Give(1_000);
    }

    [Fact(Timeout = 30_000)]
    public async Task No_more_is_under_way_than_the_window_holds()
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new SftpServerPeerOptions
        {
            Script = request => request.Type == SftpMessageType.Read ? PipelineRig.Held(request, held.Task) : null,
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(
            64 * Piece,
            options,
            new RemoteLimits { MaxTransferWindow = 8 * Piece }
        );
        SftpHandle handle = await rig.OpenHandleAsync(SftpOpenFlags.Read);
        var window = new SftpWindow(rig.Session);
        await using var reader = new SftpReadPipeline(window, handle, 0, 64 * Piece, Piece, rampUp: false);

        Task<long> reading = ReadToEndAsync(reader, 0);
        Assert.Equal(8, rig.Reads.Length);
        held.SetResult();
        Assert.Equal(64 * Piece, await reading);
        Assert.Equal(8 * Piece, rig.Peer.MostInFlight);
        PipelineRig.ExpectFree(window);
    }

    // The server says at once of every piece behind the end that there is none, while the reader still waits for the first one.
    [Fact(Timeout = 30_000)]
    public async Task A_file_that_ends_long_before_its_length_costs_no_more_requests_than_the_window_holds()
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using PipelineRig rig = await PipelineRig.OpenAsync(
            Piece,
            HoldFirst(held.Task),
            new RemoteLimits { MaxTransferWindow = 8 * Piece }
        );
        SftpHandle handle = await rig.OpenHandleAsync(SftpOpenFlags.Read);
        var window = new SftpWindow(rig.Session);
        await using var reader = new SftpReadPipeline(window, handle, 0, long.MaxValue, Piece, rampUp: false);

        Task<long> reading = ReadToEndAsync(reader, 0);
        held.SetResult();
        Assert.Equal(Piece, await reading);

        // One more goes out for the first one, whose room is free by then.
        Assert.InRange(rig.Reads.Length, 2, 9);

        // The room of the pieces that were given up comes back with their answers, which may still be on their way.
        while (!window.TryTake((int)window.Size))
        {
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }
    }

    // A piece of 255 KiB hardly fits into the window, and each answer leaves a rest to be asked for. If a reader that holds an
    // answer waited for room, the readers would wait for one another until the time is up.
    [Theory(Timeout = 60_000)]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(false, 8)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(true, 8)]
    public async Task Files_that_share_a_window_are_all_read_to_their_end(bool isRandom, int count)
    {
        // An answer of a random length leaves a smaller piece each time, so that such a file takes many requests.
        int length = isRandom ? 100_000 : 1_000_000;
        var random = new Random(20);
        var options = new SftpServerPeerOptions
        {
            Habits = SftpServerHabits.ShortAnswers | SftpServerHabits.AnswersOvertake,
            Script = request => isRandom && request.Type == SftpMessageType.Read ? PipelineRig.Cut(request, random) : null,
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(
            length,
            options,
            new RemoteLimits { MaxTransferWindow = 300_000 }
        );
        var window = new SftpWindow(rig.Session);

        long[] ends = await Task.WhenAll(Enumerable.Range(0, count).Select(_ => ReadFileAsync()));
        Assert.Equal(Enumerable.Repeat((long)length, count), ends);
        PipelineRig.ExpectFree(window);

        async Task<long> ReadFileAsync()
        {
            SftpHandle handle = await rig.OpenHandleAsync(SftpOpenFlags.Read);
            await using var reader = new SftpReadPipeline(window, handle, 0, length, 261_120, rampUp: false);
            return await ReadToEndAsync(reader, 0);
        }
    }

    // Each piece gets one at first.
    [Fact(Timeout = 30_000)]
    public async Task An_answer_without_a_byte_is_asked_for_once_more()
    {
        HashSet<long> seen = [];
        var options = new SftpServerPeerOptions
        {
            Script = request =>
                request.Type == SftpMessageType.Read && seen.Add(request.Offset) ? PipelineRig.Part(request, 0) : null,
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(3 * Piece, options);
        SftpHandle handle = await rig.OpenHandleAsync(SftpOpenFlags.Read);
        var window = new SftpWindow(rig.Session);
        await using var reader = new SftpReadPipeline(window, handle, 0, 3 * Piece, Piece, rampUp: false);

        Assert.Equal(3 * Piece, await ReadToEndAsync(reader, 0));
        const string Each = "0+4096 4096+4096 8192+4096 12288+4096";
        Assert.Equal($"{Each} {Each}", string.Join(' ', rig.Reads));
        PipelineRig.ExpectFree(window);
    }

    // `sftp` went on asking until OpenSSH 10.4.
    [Fact(Timeout = 30_000)]
    public async Task A_server_that_never_gives_a_byte_ends_the_session()
    {
        var options = new SftpServerPeerOptions
        {
            Script = static request => request.Type == SftpMessageType.Read ? PipelineRig.Part(request, 0) : null,
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(3 * Piece, options);
        SftpHandle handle = await rig.OpenHandleAsync(SftpOpenFlags.Read);
        var window = new SftpWindow(rig.Session);
        await using var reader = new SftpReadPipeline(window, handle, 0, 3 * Piece, Piece, rampUp: true);

        RemoteProtocolException breach = await Assert.ThrowsAsync<RemoteProtocolException>(async () =>
            await reader.ReadAsync(Token)
        );
        Assert.Equal(["0+4096", "0+4096"], rig.Reads);
        Assert.Same(breach, await Record.ExceptionAsync(() => rig.Session.Completion.WaitAsync(Token)));
        Assert.Same(breach, await Record.ExceptionAsync(async () => await reader.ReadAsync(Token)));
        PipelineRig.ExpectFree(window);
    }

    // The reader may try again, there and not at the beginning.
    [Fact(Timeout = 30_000)]
    public async Task A_refusal_is_thrown_and_a_later_call_asks_there_again()
    {
        bool refuses = true;
        var options = new SftpServerPeerOptions
        {
            Script = request =>
                refuses && IsReadAt(request, Piece) ? PipelineRig.Refused(request, SftpError.PermissionDenied) : null,
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(4 * Piece, options);
        SftpHandle handle = await rig.OpenHandleAsync(SftpOpenFlags.Read);
        var window = new SftpWindow(rig.Session);
        await using var reader = new SftpReadPipeline(window, handle, 0, 4 * Piece, Piece, rampUp: false);
        (await reader.ReadAsync(Token))!.Dispose();

        SftpException refusal = await Assert.ThrowsAsync<SftpException>(async () => await reader.ReadAsync(Token));
        Assert.Equal(SftpError.PermissionDenied, refusal.Reason);
        Assert.Equal(PipelineRig.Path, refusal.Path);
        Assert.Equal("The server refused to read \"/home/user/file\": permission denied.", refusal.Message);
        // The answers to what was asked for behind it were here, and nobody wants them any more.
        PipelineRig.ExpectFree(window);

        refuses = false;
        Assert.Equal(4 * Piece, await ReadToEndAsync(reader, Piece));
        Assert.False(rig.Session.Completion.IsCompleted);
    }

    [Fact(Timeout = 30_000)]
    public async Task What_is_no_answer_to_a_read_ends_the_session()
    {
        (string What, Func<uint, byte[]> Answer)[] rows =
        [
            ("a success without bytes", static id => SftpPeerMessages.Status(id, SftpError.None)),
            ("a status of two bytes", static id => SftpPeerMessages.Message(SftpMessageType.Status, id, [0, 0])),
            (
                "a refusal whose text of nine bytes has one",
                static id => SftpPeerMessages.Message(SftpMessageType.Status, id, [0, 0, 0, 4, 0, 0, 0, 9, (byte)'x'])
            ),
            ("one byte more than was asked for", static id => SftpPeerMessages.Data(id, new byte[Piece + 1])),
            ("a handle", static id => SftpPeerMessages.Handle(id, "x"u8)),
        ];
        List<string> wrong = [];
        foreach ((string what, Func<uint, byte[]> answer) in rows)
        {
            var options = new SftpServerPeerOptions
            {
                Script = request => request.Type == SftpMessageType.Read ? new SftpPeerAnswer(answer(request.Id)) : null,
            };
            await using PipelineRig rig = await PipelineRig.OpenAsync(Piece, options);
            SftpHandle handle = await rig.OpenHandleAsync(SftpOpenFlags.Read);
            await using var reader = new SftpReadPipeline(new SftpWindow(rig.Session), handle, 0, Piece, Piece, rampUp: true);
            Exception? thrown = await Record.ExceptionAsync(async () => await reader.ReadAsync(Token));
            Exception? ended = rig.Session.Completion.IsCompleted
                ? await Record.ExceptionAsync(() => rig.Session.Completion)
                : null;
            if (thrown is not RemoteProtocolException || !ReferenceEquals(thrown, ended))
            {
                wrong.Add(
                    $"{what}: {thrown?.ToString() ?? "nothing"}, and the session ended with {ended?.ToString() ?? "nothing"}"
                );
            }
        }

        Assert.Empty(wrong);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_cancelled_call_loses_nothing()
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using PipelineRig rig = await PipelineRig.OpenAsync(3 * Piece, HoldFirst(held.Task));
        SftpHandle handle = await rig.OpenHandleAsync(SftpOpenFlags.Read);
        await using var reader = new SftpReadPipeline(new SftpWindow(rig.Session), handle, 0, 3 * Piece, Piece, rampUp: false);
        using var cancelling = CancellationTokenSource.CreateLinkedTokenSource(Token);

        Task<SftpReply?> waiting = reader.ReadAsync(cancelling.Token).AsTask();
        await cancelling.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await reader.ReadAsync(cancelling.Token));
        held.SetResult();
        Assert.Equal(3 * Piece, await ReadToEndAsync(reader, 0));
        Assert.Equal("0+4096 4096+4096 8192+4096 12288+4096", string.Join(' ', rig.Reads));
    }

    // Somebody else has the whole window, or every place for a request.
    [Theory(Timeout = 30_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_cancelled_wait_takes_no_room(bool isForRoom)
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new SftpServerPeerOptions
        {
            Script = request => request.Type == SftpMessageType.Stat ? PipelineRig.Held(request, held.Task) : null,
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(3 * Piece, options, new RemoteLimits { MaxSftpRequests = 2 });
        SftpHandle handle = await rig.OpenHandleAsync(SftpOpenFlags.Read);
        var window = new SftpWindow(rig.Session);
        await using var reader = new SftpReadPipeline(window, handle, 0, 3 * Piece, Piece, rampUp: false);
        using var cancelling = CancellationTokenSource.CreateLinkedTokenSource(Token);
        int all = (int)window.Size;
        Task<SftpReply>[] others = [];
        if (isForRoom)
        {
            Assert.True(window.TryTake(all));
        }
        else
        {
            others = [LookAsync(), LookAsync()];
        }

        Task<SftpReply?> waiting = reader.ReadAsync(cancelling.Token).AsTask();
        Assert.False(waiting.IsCompleted);
        await cancelling.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        Assert.Empty(rig.Reads);
        if (isForRoom)
        {
            window.Give(all);
        }

        PipelineRig.ExpectFree(window);
        held.SetResult();
        foreach (Task<SftpReply> other in others)
        {
            (await other).Dispose();
        }

        // Two requests at a time are enough.
        Assert.Equal(3 * Piece, await ReadToEndAsync(reader, 0));

        Task<SftpReply> LookAsync() =>
            rig.Session.CallAsync(
                new SftpMessage(SftpMessageType.Stat).Path(PipelineRig.Path),
                SftpMessageType.Attributes,
                Token
            );
    }

    // The answers are here when the reader is disposed, or they come later and are read past.
    [Theory(Timeout = 30_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_was_asked_for_gives_its_room_back_when_nobody_wants_it(bool areHere)
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new SftpServerPeerOptions
        {
            Script = request =>
                request.Type == SftpMessageType.Read && request.Offset > 0 && !areHere
                    ? PipelineRig.Held(request, held.Task)
                    : null,
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(4 * Piece, options);
        SftpHandle handle = await rig.OpenHandleAsync(SftpOpenFlags.Read);
        var window = new SftpWindow(rig.Session);
        var reader = new SftpReadPipeline(window, handle, 0, 4 * Piece, Piece, rampUp: false);
        (await reader.ReadAsync(Token))!.Dispose();
        Assert.Equal(5, rig.Reads.Length);

        await reader.DisposeAsync();
        await reader.DisposeAsync();
        if (!areHere)
        {
            Assert.False(window.TryTake((int)window.Size));
            held.SetResult();
            int all = (int)window.Size;
            await window.TakeAsync(all, Token);
            window.Give(all);
        }

        PipelineRig.ExpectFree(window);
        Assert.False(rig.Session.Completion.IsCompleted);
    }

    // A stream that is written to in between does that.
    [Fact(Timeout = 30_000)]
    public async Task A_reader_that_was_abandoned_goes_on_where_it_stopped()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(4 * Piece);
        SftpHandle handle = await rig.OpenHandleAsync(SftpOpenFlags.Read);
        var window = new SftpWindow(rig.Session);
        await using var reader = new SftpReadPipeline(window, handle, 0, 4 * Piece, Piece, rampUp: false);
        (await reader.ReadAsync(Token))!.Dispose();

        reader.Abandon();
        PipelineRig.ExpectFree(window);
        Assert.Equal(4 * Piece, await ReadToEndAsync(reader, Piece));
    }

    [Fact(Timeout = 30_000)]
    public async Task The_end_of_the_session_is_thrown_by_what_waits_and_by_what_comes_later()
    {
        var options = new SftpServerPeerOptions
        {
            Script = static request => request.Type == SftpMessageType.Read ? new SftpPeerAnswer() : null,
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(4 * Piece, options);
        SftpHandle handle = await rig.OpenHandleAsync(SftpOpenFlags.Read);
        var window = new SftpWindow(rig.Session);
        await using var reader = new SftpReadPipeline(window, handle, 0, 4 * Piece, Piece, rampUp: false);
        Task<SftpReply?> waiting = reader.ReadAsync(Token).AsTask();

        var cause = new RemoteConnectionException("The cable was cut.", isTransient: false);
        rig.Peer.End(cause);
        Assert.Same(cause, await Record.ExceptionAsync(() => waiting.WaitAsync(Token)));
        Assert.Same(cause, await Record.ExceptionAsync(async () => await reader.ReadAsync(Token)));
        PipelineRig.ExpectFree(window);
    }

    // A server may state any length. Once the session has ended every request fails at once and gives its room back, so that the
    // window holds up nobody who asks for one piece after the other: here for a quarter of a million.
    [Fact(Timeout = 30_000)]
    public async Task Nothing_is_asked_ahead_once_the_session_has_ended()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(Piece);
        SftpHandle handle = await rig.OpenHandleAsync(SftpOpenFlags.Read);
        var window = new SftpWindow(rig.Session);
        rig.Peer.End(null);

        var readings = new List<Task>();
        long allocated = AllocatedBytes.Of(() =>
        {
            var reader = new SftpReadPipeline(window, handle, 0, 1L << 30, Piece, rampUp: false);
            readings.Add(reader.ReadAsync(Token).AsTask());
        });

        Assert.InRange(allocated, 0, 1024 * 1024);
        foreach (Task reading in readings)
        {
            await Assert.ThrowsAsync<RemoteConnectionException>(() => reading);
        }

        PipelineRig.ExpectFree(window);
    }

    // Every place is taken when the short answer is looked at, and whoever waits for one goes away. The answer has to be there
    // still for the next one.
    [Fact(Timeout = 30_000)]
    public async Task A_short_answer_outlives_a_cancelled_wait_for_the_place_of_its_rest()
    {
        // Without RunContinuationsAsynchronously, so the client has the answer when SetResult returns.
        var shortly = new TaskCompletionSource();
        var others = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new SftpServerPeerOptions
        {
            Script = request =>
                IsReadAt(request, 0) ? PipelineRig.Part(request, 1_000) with { After = shortly.Task }
                : IsReadAt(request, Piece) || request.Type == SftpMessageType.FStat ? PipelineRig.Held(request, others.Task)
                : null,
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(2 * Piece, options, new RemoteLimits { MaxSftpRequests = 2 });
        SftpHandle handle = await rig.OpenHandleAsync(SftpOpenFlags.Read);
        var window = new SftpWindow(rig.Session);
        await using var reader = new SftpReadPipeline(window, handle, 0, 2 * Piece, Piece, rampUp: false);
        await ExpectCancelledAsync();
        Assert.Equal(["0+4096", "4096+4096"], rig.Reads);

        // It waits for a place, and gets the one of the short answer.
        Task<SftpAttributes> asking = handle.GetAttributesAsync(Token);
        shortly.SetResult();
        Assert.Contains(rig.Peer.Requests, static request => request.Type == SftpMessageType.FStat);
        await ExpectCancelledAsync();
        Assert.Equal(2, rig.Reads.Length);

        others.SetResult();
        await asking;
        Assert.Equal(2 * Piece, await ReadToEndAsync(reader, 0));
        Assert.Contains("1000+3096", rig.Reads);
        PipelineRig.ExpectFree(window);

        async Task ExpectCancelledAsync()
        {
            using var cancelling = CancellationTokenSource.CreateLinkedTokenSource(Token);
            Task<SftpReply?> waiting = reader.ReadAsync(cancelling.Token).AsTask();
            Assert.False(waiting.IsCompleted);
            await cancelling.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        }
    }

    private static bool IsReadAt(SftpPeerRequest request, long offset) =>
        request.Type == SftpMessageType.Read && request.Offset == offset;

    private static SftpServerPeerOptions HoldFirst(Task until) =>
        new() { Script = request => IsReadAt(request, 0) ? PipelineRig.Held(request, until) : null };

    // Reads on from an offset, holds every byte against the file's pattern, and says where the file ended.
    private static async Task<long> ReadToEndAsync(SftpReadPipeline reader, long offset)
    {
        while (await reader.ReadAsync(Token) is { } reply)
        {
            using (reply)
            {
                Assert.True(SftpPeerFiles.IsPattern(offset, reply.Body.Span), $"The file holds something else at {offset}.");
                offset += reply.Body.Length;
            }
        }

        return offset;
    }
}

// A session with a scripted server, and the one file on it that a pipeline or a stream works on.
internal sealed class PipelineRig : IAsyncDisposable
{
    public const string Path = "/home/user/file";

    private PipelineRig(SftpSession session, SftpServerPeer peer, SftpPeerFiles files)
    {
        Session = session;
        Peer = peer;
        Files = files;
    }

    public SftpSession Session { get; }

    public SftpServerPeer Peer { get; }

    public SftpPeerFiles Files { get; }

    // The READs and the WRITEs that have arrived so far. "8192+4096" is one of 4,096 bytes from the offset 8,192 on.
    public string[] Reads => PiecesOf(SftpMessageType.Read);

    public string[] Writes => PiecesOf(SftpMessageType.Write);

    // The file has so many bytes of the pattern.
    public static async Task<PipelineRig> OpenAsync(
        long length,
        SftpServerPeerOptions? options = null,
        RemoteLimits? limits = null,
        ISimpleLogger? logger = null
    )
    {
        var files = new SftpPeerFiles();
        files.AddPattern(Path, length);
        SftpServerPeer? peer = null;
        var settings = new SftpSessionSettings(
            new RemoteEndpoint("peer.test", 22),
            "SSH-2.0-OpenSSH_10.6",
            limits ?? RemoteLimits.Default,
            logger,
            TimeProvider.System
        );
        SftpSession session = await SftpSession.OpenAsync(
            SftpServerPeer.Open(files, options, opened => peer = opened),
            settings,
            TestContext.Current.CancellationToken
        );
        return new PipelineRig(session, peer!, files);
    }

    public Task<SftpHandle> OpenHandleAsync(SftpOpenFlags flags) =>
        Session.OpenHandleAsync(Path, flags, permissions: null, TestContext.Current.CancellationToken);

    // Nobody holds any of it: what takes as much as the whole window fits only into an empty one.
    public static void ExpectFree(SftpWindow window)
    {
        int all = (int)window.Size;
        Assert.True(window.TryTake(all), "Somebody still holds room in the window.");
        window.Give(all);
    }

    // The server does what it was asked at once, and says so once the task has ended.
    public static SftpPeerAnswer Held(SftpPeerRequest request, Task until) => new(request.Serve()) { After = until };

    public static SftpPeerAnswer Refused(SftpPeerRequest request, SftpError code, string? message = null) =>
        new(SftpPeerMessages.Status(request.Id, code, message));

    // So many bytes from where a READ starts, however many it wants.
    public static SftpPeerAnswer Part(SftpPeerRequest request, int count)
    {
        byte[] bytes = new byte[count];
        SftpPeerFiles.FillPattern(request.Offset, bytes);
        return new SftpPeerAnswer(SftpPeerMessages.Data(request.Id, bytes));
    }

    // Some of the bytes that a READ would have got, one at least, or what else there is to say.
    public static SftpPeerAnswer Cut(SftpPeerRequest request, Random random)
    {
        const int Header = SftpPeerMessages.HeaderLength + sizeof(uint);
        byte[] whole = request.Serve();
        return whole[sizeof(uint)] == (byte)SftpMessageType.Data
            ? new SftpPeerAnswer(
                SftpPeerMessages.Data(request.Id, whole.AsSpan(Header, random.Next(1, whole.Length - Header + 1)))
            )
            : new SftpPeerAnswer(whole);
    }

    public ValueTask DisposeAsync() => Session.DisposeAsync();

    private string[] PiecesOf(SftpMessageType type) =>
        [.. Peer.Requests.Where(request => request.Type == type).Select(request => $"{request.Offset}+{request.Length}")];
}
