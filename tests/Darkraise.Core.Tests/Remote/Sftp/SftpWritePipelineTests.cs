using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Sftp.Transfers;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sftp;

// How a file is written behind its caller: what goes over the wire and when, what a refusal does, and whose the room in the
// window is.
internal sealed class SftpWritePipelineTests
{
    private const int Piece = 4_096;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // A server may run WRITEs in any order and answer them in any, for each one says where its bytes go.
    [Theory(Timeout = 30_000)]
    [InlineData(SftpServerHabits.None)]
    [InlineData(SftpServerHabits.WritesInParallel)]
    [InlineData(SftpServerHabits.AnswersOvertake)]
    public async Task Each_piece_goes_behind_the_last_one(SftpServerHabits habits)
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(5_000, new SftpServerPeerOptions { Habits = habits });
        var window = new SftpWindow(rig.Session);
        var writer = new SftpWritePipeline(window, await rig.OpenHandleAsync(SftpOpenFlags.Write), 5_000);

        await WriteAsync(writer, 5_000, 15_000);
        await writer.CompleteAsync(Token);

        Assert.Equal(15_000, writer.Acknowledged);
        Assert.Equal("5000+4096 9096+4096 13192+1808", string.Join(' ', rig.Writes));
        byte[] content = rig.Files.Read(PipelineRig.Path);
        Assert.Equal(15_000, content.Length);
        Assert.True(SftpPeerFiles.IsPattern(0, content));
        PipelineRig.ExpectFree(window);
    }

    // OpenSSH's server says how much it takes. Any other one takes 32 KiB.
    [Theory(Timeout = 30_000)]
    [InlineData(SftpExtensions.Limits, 261_120)]
    [InlineData(SftpExtensions.None, 32_768)]
    public async Task A_piece_has_room_for_as_much_as_the_server_takes(SftpExtensions extensions, int expected)
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(0, new SftpServerPeerOptions { Extensions = extensions });
        var writer = new SftpWritePipeline(new SftpWindow(rig.Session), await rig.OpenHandleAsync(SftpOpenFlags.Write), 0);

        SftpMessage message = writer.Rent(out Memory<byte> data);
        Assert.Equal(expected, data.Length);
        SftpPeerFiles.FillPattern(0, data.Span);
        await writer.WriteAsync(message, expected, Token);
        // What lies behind the filled part stays here.
        message = writer.Rent(out data);
        SftpPeerFiles.FillPattern(expected, data.Span);
        await writer.WriteAsync(message, 1, Token);
        await writer.CompleteAsync(Token);

        Assert.Equal([$"0+{expected}", $"{expected}+1"], rig.Writes);
        byte[] content = rig.Files.Read(PipelineRig.Path);
        Assert.Equal(expected + 1, content.Length);
        Assert.True(SftpPeerFiles.IsPattern(0, content));
    }

    // While the network is slow the disk is read for the next one.
    [Fact(Timeout = 30_000)]
    public async Task A_piece_that_is_filled_while_the_last_one_waits_goes_behind_it()
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using PipelineRig rig = await PipelineRig.OpenAsync(
            0,
            HoldWrites(held.Task),
            new RemoteLimits { MaxTransferWindow = Piece }
        );
        var window = new SftpWindow(rig.Session);
        var writer = new SftpWritePipeline(window, await rig.OpenHandleAsync(SftpOpenFlags.Write), 0);
        await WriteAsync(writer, 0, Piece);

        SftpMessage second = Fill(writer, Piece);
        Task waiting = writer.WriteAsync(second, Piece, Token).AsTask();
        Assert.False(waiting.IsCompleted);
        SftpMessage third = Fill(writer, 2 * Piece);
        held.SetResult();
        await waiting;
        await writer.WriteAsync(third, Piece, Token);
        await writer.CompleteAsync(Token);

        Assert.Equal("0+4096 4096+4096 8192+4096", string.Join(' ', rig.Writes));
        Assert.True(SftpPeerFiles.IsPattern(0, rig.Files.Read(PipelineRig.Path)));
        PipelineRig.ExpectFree(window);
    }

    [Fact(Timeout = 30_000)]
    public async Task No_more_is_under_way_than_the_window_holds()
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using PipelineRig rig = await PipelineRig.OpenAsync(
            0,
            HoldWrites(held.Task),
            new RemoteLimits { MaxTransferWindow = 8 * Piece }
        );
        var window = new SftpWindow(rig.Session);
        var writer = new SftpWritePipeline(window, await rig.OpenHandleAsync(SftpOpenFlags.Write), 0);

        Task writing = WriteAsync(writer, 0, 64 * Piece);
        Assert.Equal(8, rig.Writes.Length);
        Assert.False(writing.IsCompleted);
        held.SetResult();
        await writing;
        await writer.CompleteAsync(Token);

        Assert.Equal(64 * Piece, writer.Acknowledged);
        Assert.Equal(8 * Piece, rig.Peer.MostInFlight);
        PipelineRig.ExpectFree(window);
    }

    // Its source stands still, say, and the other files of the tree need the room.
    [Fact(Timeout = 30_000)]
    public async Task What_the_server_has_acknowledged_holds_no_room_for_as_long_as_nobody_looks()
    {
        // Without RunContinuationsAsynchronously, so the client has the answer when SetResult returns.
        var held = new TaskCompletionSource();
        await using PipelineRig rig = await PipelineRig.OpenAsync(0, HoldWrites(held.Task));
        var window = new SftpWindow(rig.Session);
        var writer = new SftpWritePipeline(window, await rig.OpenHandleAsync(SftpOpenFlags.Write), 0);
        await WriteAsync(writer, 0, Piece);
        int most = (int)window.Size - 200;
        Assert.False(window.TryTake(most));
        held.SetResult();
        Assert.True(window.TryTake(most));
        window.Give(most);
        await writer.CompleteAsync(Token);
        PipelineRig.ExpectFree(window);
    }

    // Such a piece goes alone, so the writer has to read the answer to his last one first: it holds a little room until then.
    [Fact(Timeout = 30_000)]
    public async Task Pieces_that_are_larger_than_the_window_go_one_after_the_other()
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using PipelineRig rig = await PipelineRig.OpenAsync(
            0,
            HoldWrites(held.Task),
            new RemoteLimits { MaxTransferWindow = Piece / 2 }
        );
        var window = new SftpWindow(rig.Session);
        var writer = new SftpWritePipeline(window, await rig.OpenHandleAsync(SftpOpenFlags.Write), 0);
        Task writing = WriteAsync(writer, 0, 5 * Piece);
        Assert.False(writing.IsCompleted);
        Assert.Single(rig.Writes);
        held.SetResult();
        await writing;
        await writer.CompleteAsync(Token);
        Assert.Equal(5 * Piece, writer.Acknowledged);
        Assert.Equal(Piece, rig.Peer.MostInFlight);
        PipelineRig.ExpectFree(window);
    }

    // A server that answers the first WRITE last would have this side keep any number of answers.
    [Fact(Timeout = 30_000)]
    public async Task Behind_a_piece_without_an_answer_no_more_is_written_than_the_window_holds()
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new SftpServerPeerOptions
        {
            Script = request => IsWriteAt(request, 0) ? PipelineRig.Held(request, held.Task) : null,
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(0, options, new RemoteLimits { MaxTransferWindow = 8 * Piece });
        var writer = new SftpWritePipeline(new SftpWindow(rig.Session), await rig.OpenHandleAsync(SftpOpenFlags.Write), 0);
        Task writing = WriteAsync(writer, 0, 20 * Piece);
        Assert.False(writing.IsCompleted);
        Assert.InRange(rig.Writes.Length, 1, 8);
        held.SetResult();
        await writing;
        await writer.CompleteAsync(Token);
        Assert.Equal(20 * Piece, writer.Acknowledged);
    }

    // Where the server looks for the end of the file itself, the next piece must not come before the last one is there.
    [Theory(Timeout = 30_000)]
    [InlineData(1, 1)]
    [InlineData(Piece, 1)]
    [InlineData((2 * Piece) - 1, 1)]
    [InlineData(2 * Piece, 2)]
    [InlineData(5 * Piece, 5)]
    public async Task A_second_piece_leaves_only_while_both_fit_into_what_may_be_unacknowledged(long most, int expected)
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using PipelineRig rig = await PipelineRig.OpenAsync(0, HoldWrites(held.Task));
        SftpHandle handle = await rig.OpenHandleAsync(SftpOpenFlags.Write);
        var writer = new SftpWritePipeline(new SftpWindow(rig.Session), handle, 0, most);

        Task writing = WriteAsync(writer, 0, 10 * Piece);
        Assert.Equal(expected, rig.Writes.Length);
        held.SetResult();
        await writing;
        await writer.CompleteAsync(Token);

        Assert.Equal(expected * Piece, rig.Peer.MostInFlight);
        Assert.Equal(10 * Piece, writer.Acknowledged);
    }

    // An answer says nothing about the WRITEs before it, which a server may run later.
    [Fact(Timeout = 30_000)]
    public async Task Only_what_has_no_gap_before_it_is_acknowledged()
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new SftpServerPeerOptions
        {
            Script = request => IsWriteAt(request, Piece) ? PipelineRig.Held(request, held.Task) : null,
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(0, options);
        SftpHandle handle = await rig.OpenHandleAsync(SftpOpenFlags.Write);
        var writer = new SftpWritePipeline(new SftpWindow(rig.Session), handle, 0);

        await WriteAsync(writer, 0, 4 * Piece);
        await writer.CheckAsync(Token);
        Assert.Equal(4, rig.Writes.Length);
        Assert.Equal(Piece, writer.Acknowledged);
        held.SetResult();
        await writer.CompleteAsync(Token);
        Assert.Equal(4 * Piece, writer.Acknowledged);
    }

    // The bytes that are still under way could land in the file behind the caller's back, so their answers are waited for. The
    // first refusal in the file's order is the one that counts.
    [Theory(Timeout = 30_000)]
    [InlineData("CompleteAsync")]
    [InlineData("CheckAsync")]
    [InlineData("WriteAsync")]
    public async Task A_refusal_is_thrown_once_the_open_answers_have_come_and_by_every_later_call(string first)
    {
        // Without RunContinuationsAsynchronously, so the client has the answer when SetResult returns.
        var refused = new TaskCompletionSource();
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new SftpServerPeerOptions
        {
            Script = request =>
                IsWriteAt(request, Piece)
                    ? PipelineRig.Refused(request, SftpError.Failure, "No space left on device") with
                    {
                        After = refused.Task,
                    }
                : IsWriteAt(request, 2 * Piece) ? PipelineRig.Held(request, held.Task)
                : IsWriteAt(request, 3 * Piece)
                    ? PipelineRig.Refused(request, SftpError.PermissionDenied) with
                    {
                        After = held.Task,
                    }
                : null,
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(0, options);
        var window = new SftpWindow(rig.Session);
        var writer = new SftpWritePipeline(window, await rig.OpenHandleAsync(SftpOpenFlags.Write), 0);

        await WriteAsync(writer, 0, 4 * Piece);
        refused.SetResult();
        Task meeting = first switch
        {
            "CompleteAsync" => writer.CompleteAsync(Token).AsTask(),
            "CheckAsync" => writer.CheckAsync(Token).AsTask(),
            _ => WriteAsync(writer, 4 * Piece, 5 * Piece),
        };
        Assert.False(meeting.IsCompleted);
        held.SetResult();
        SftpException refusal = await Assert.ThrowsAsync<SftpException>(() => meeting);

        Assert.Equal(
            "The server refused to write to \"/home/user/file\": failure. It says: \"No space left on device\".",
            refusal.Message
        );
        Assert.Equal(SftpError.Failure, refusal.Reason);
        Assert.Equal(PipelineRig.Path, refusal.Path);
        Assert.Equal("No space left on device", refusal.ServerMessage);
        Assert.Equal(Piece, writer.Acknowledged);
        PipelineRig.ExpectFree(window);

        Assert.Same(refusal, await Record.ExceptionAsync(() => WriteAsync(writer, 4 * Piece, 5 * Piece)));
        Assert.Same(refusal, await Record.ExceptionAsync(async () => await writer.CheckAsync(Token)));
        Assert.Same(refusal, await Record.ExceptionAsync(async () => await writer.CompleteAsync(Token)));
        Assert.Equal(4, rig.Writes.Length);
        Assert.False(rig.Session.Completion.IsCompleted);
        PipelineRig.ExpectFree(window);
    }

    // A piece of 255 KiB hardly fits into the window. Every other file writes small ones, and has several of them under way. The
    // scripted server holds each one against the pattern.
    [Theory(Timeout = 60_000)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(8)]
    public async Task Files_that_share_a_window_are_all_written_to_their_end(int count)
    {
        const int Length = 1_000_000;
        var options = new SftpServerPeerOptions
        {
            Habits = SftpServerHabits.WritesInParallel | SftpServerHabits.AnswersOvertake,
            KeepsNothing = true,
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(0, options, new RemoteLimits { MaxTransferWindow = 300_000 });
        var window = new SftpWindow(rig.Session);

        long[] ends = await Task.WhenAll(Enumerable.Range(0, count).Select(WriteFileAsync));
        Assert.Equal(Enumerable.Repeat((long)Length, count), ends);
        PipelineRig.ExpectFree(window);

        async Task<long> WriteFileAsync(int index)
        {
            int most = index % 2 == 0 ? 261_120 : 10_000;
            var writer = new SftpWritePipeline(window, await rig.OpenHandleAsync(SftpOpenFlags.Write), 0);
            int offset = 0;
            while (offset < Length)
            {
                SftpMessage message = writer.Rent(out Memory<byte> data);
                int length = Math.Min(Math.Min(data.Length, most), Length - offset);
                SftpPeerFiles.FillPattern(offset, data.Span[..length]);
                await writer.WriteAsync(message, length, Token);
                offset += length;
            }

            await writer.CompleteAsync(Token);
            return writer.Acknowledged;
        }
    }

    // It waits for room in the window, for a place among the requests, or for the answer to the WRITE before it.
    [Theory(Timeout = 30_000)]
    [InlineData("room")]
    [InlineData("a place")]
    [InlineData("an answer")]
    public async Task A_cancelled_write_has_sent_nothing_and_can_be_made_again(string awaited)
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var limits = new RemoteLimits
        {
            MaxTransferWindow = awaited == "room" ? Piece : 64 * Piece,
            MaxSftpRequests = awaited == "a place" ? 1 : 64,
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(0, HoldWrites(held.Task), limits);
        var window = new SftpWindow(rig.Session);
        SftpHandle handle = await rig.OpenHandleAsync(SftpOpenFlags.Write);
        var writer = new SftpWritePipeline(window, handle, 0, awaited == "an answer" ? 1 : long.MaxValue);
        await WriteAsync(writer, 0, Piece);
        SftpMessage message = Fill(writer, Piece);
        using var cancelling = CancellationTokenSource.CreateLinkedTokenSource(Token);

        Task waiting = writer.WriteAsync(message, Piece, cancelling.Token).AsTask();
        Assert.False(waiting.IsCompleted);
        await cancelling.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await writer.WriteAsync(message, Piece, cancelling.Token)
        );
        Assert.Equal(["0+4096"], rig.Writes);

        Task again = writer.WriteAsync(message, Piece, Token).AsTask();
        held.SetResult();
        await again;
        await writer.CompleteAsync(Token);
        Assert.Equal(["0+4096", "4096+4096"], rig.Writes);
        Assert.Equal(2 * Piece, writer.Acknowledged);
        Assert.True(SftpPeerFiles.IsPattern(0, rig.Files.Read(PipelineRig.Path)));
        PipelineRig.ExpectFree(window);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_cancelled_wait_for_the_answers_can_be_taken_up_again()
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using PipelineRig rig = await PipelineRig.OpenAsync(0, HoldWrites(held.Task));
        var window = new SftpWindow(rig.Session);
        var writer = new SftpWritePipeline(window, await rig.OpenHandleAsync(SftpOpenFlags.Write), 0);
        await WriteAsync(writer, 0, 3 * Piece);
        using var cancelling = CancellationTokenSource.CreateLinkedTokenSource(Token);

        Task completing = writer.CompleteAsync(cancelling.Token).AsTask();
        Assert.False(completing.IsCompleted);
        await cancelling.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => completing);
        Assert.Equal(0, writer.Acknowledged);

        held.SetResult();
        await writer.CompleteAsync(Token);
        Assert.Equal(3 * Piece, writer.Acknowledged);
        PipelineRig.ExpectFree(window);
    }

    // A transfer that fails on this side leaves its answers to nobody, and the other files of a tree wait for the room in them.
    // They are here by then, or they come later and are read past.
    [Theory(Timeout = 30_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_was_sent_gives_its_room_back_when_nobody_waits_for_it(bool areHere)
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using PipelineRig rig = await PipelineRig.OpenAsync(0, areHere ? null : HoldWrites(held.Task));
        var window = new SftpWindow(rig.Session);
        var writer = new SftpWritePipeline(window, await rig.OpenHandleAsync(SftpOpenFlags.Write), 0);
        await WriteAsync(writer, 0, 4 * Piece);
        Assert.False(window.TryTake((int)window.Size));

        writer.Abandon();
        writer.Abandon();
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

    [Fact(Timeout = 30_000)]
    public async Task What_is_no_answer_to_a_write_ends_the_session()
    {
        (string What, Func<uint, byte[]> Answer)[] rows =
        [
            ("a status of two bytes", static id => SftpPeerMessages.Message(SftpMessageType.Status, id, [0, 0])),
            ("bytes of a file", static id => SftpPeerMessages.Data(id, new byte[1])),
        ];
        List<string> wrong = [];
        foreach ((string what, Func<uint, byte[]> answer) in rows)
        {
            var options = new SftpServerPeerOptions
            {
                Script = request => request.Type == SftpMessageType.Write ? new SftpPeerAnswer(answer(request.Id)) : null,
            };
            await using PipelineRig rig = await PipelineRig.OpenAsync(0, options);
            var window = new SftpWindow(rig.Session);
            var writer = new SftpWritePipeline(window, await rig.OpenHandleAsync(SftpOpenFlags.Write), 0);
            await WriteAsync(writer, 0, Piece);
            Exception? thrown = await Record.ExceptionAsync(async () => await writer.CompleteAsync(Token));
            Exception? ended = rig.Session.Completion.IsCompleted
                ? await Record.ExceptionAsync(() => rig.Session.Completion)
                : null;
            if (thrown is not RemoteProtocolException || !ReferenceEquals(thrown, ended))
            {
                wrong.Add(
                    $"{what}: {thrown?.ToString() ?? "nothing"}, and the session ended with {ended?.ToString() ?? "nothing"}"
                );
            }

            PipelineRig.ExpectFree(window);
        }

        Assert.Empty(wrong);
    }

    [Fact(Timeout = 30_000)]
    public async Task The_end_of_the_session_is_thrown_by_what_waits_and_by_what_comes_later()
    {
        var options = new SftpServerPeerOptions
        {
            Script = static request => request.Type == SftpMessageType.Write ? new SftpPeerAnswer() : null,
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(0, options, new RemoteLimits { MaxTransferWindow = 2 * Piece });
        var window = new SftpWindow(rig.Session);
        SftpHandle handle = await rig.OpenHandleAsync(SftpOpenFlags.Write);
        var writer = new SftpWritePipeline(window, handle, 0);
        Task writing = WriteAsync(writer, 0, 3 * Piece);
        Assert.False(writing.IsCompleted);

        var cause = new RemoteConnectionException("The cable was cut.", isTransient: false);
        rig.Peer.End(cause);
        Assert.Same(cause, await Record.ExceptionAsync(() => writing.WaitAsync(Token)));
        Assert.Same(cause, await Record.ExceptionAsync(async () => await writer.CompleteAsync(Token)));
        Assert.Same(cause, await Record.ExceptionAsync(() => WriteAsync(writer, 2 * Piece, 3 * Piece)));
        Assert.Equal(0, writer.Acknowledged);
        PipelineRig.ExpectFree(window);

        // One that starts behind the end has no answers to look at, but it may not say that the bytes are there.
        var late = new SftpWritePipeline(window, handle, 0);
        Assert.Same(
            cause,
            await Record.ExceptionAsync(async () =>
            {
                await WriteAsync(late, 0, Piece);
                await late.CompleteAsync(Token);
            })
        );
        Assert.Equal(2, rig.Writes.Length);
        PipelineRig.ExpectFree(window);
    }

    private static bool IsWriteAt(SftpPeerRequest request, long offset) =>
        request.Type == SftpMessageType.Write && request.Offset == offset;

    private static SftpServerPeerOptions HoldWrites(Task until) =>
        new() { Script = request => request.Type == SftpMessageType.Write ? PipelineRig.Held(request, until) : null };

    // A WRITE for so many bytes of the pattern.
    private static SftpMessage Fill(SftpWritePipeline writer, long offset, int length = Piece)
    {
        SftpMessage message = writer.Rent(length, out Memory<byte> data);
        SftpPeerFiles.FillPattern(offset, data.Span);
        return message;
    }

    // Writes the pattern from the offset up to the end, a piece at a time.
    private static async Task WriteAsync(SftpWritePipeline writer, long offset, long end)
    {
        while (offset < end)
        {
            int length = (int)Math.Min(Piece, end - offset);
            SftpMessage message = Fill(writer, offset, length);
            try
            {
                await writer.WriteAsync(message, length, Token);
            }
            catch
            {
                message.Release();
                throw;
            }

            offset += length;
        }
    }
}
