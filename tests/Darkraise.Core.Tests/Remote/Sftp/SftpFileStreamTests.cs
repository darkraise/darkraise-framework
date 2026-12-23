using System.Buffers.Binary;
using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;

namespace Darkraise.Tests.Remote.Sftp;

// An open file as the Stream that applications get: what each member asks the server for and when, and what it throws.
//
// A stream is disposed only where the test is about that. While the server holds an answer back the stream would wait for it, and
// a test that fails there would hang. The rig ends the whole session.
internal sealed class SftpFileStreamTests
{
    private const int Piece = 32 * 1024;

    // INIT and the question for the server's limits come first, then the OPEN and the FSTAT of the stream.
    private const int Greeting = 2;
    private const int Opening = 4;

    private const string DiskFull = "No space left on device";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The bits of an OPEN: 1 read, 2 write, 4 append, 8 create, 16 truncate, 32 exclusive. Truncate says nothing without create,
    // so a file that must be there is opened as it is and then cut off.
    [Theory(Timeout = 30_000)]
    [InlineData(FileMode.Open, FileAccess.Read, 1)]
    [InlineData(FileMode.Open, FileAccess.Write, 2)]
    [InlineData(FileMode.Open, FileAccess.ReadWrite, 3)]
    [InlineData(FileMode.CreateNew, FileAccess.Write, 2 + 8 + 32)]
    [InlineData(FileMode.CreateNew, FileAccess.ReadWrite, 3 + 8 + 32)]
    [InlineData(FileMode.Create, FileAccess.Write, 2 + 8 + 16)]
    [InlineData(FileMode.Create, FileAccess.ReadWrite, 3 + 8 + 16)]
    [InlineData(FileMode.OpenOrCreate, FileAccess.Read, 1 + 8)]
    [InlineData(FileMode.OpenOrCreate, FileAccess.Write, 2 + 8)]
    [InlineData(FileMode.OpenOrCreate, FileAccess.ReadWrite, 3 + 8)]
    [InlineData(FileMode.Truncate, FileAccess.Write, 2)]
    [InlineData(FileMode.Truncate, FileAccess.ReadWrite, 3)]
    [InlineData(FileMode.Append, FileAccess.Write, 2 + 4 + 8)]
    public async Task A_mode_and_an_access_become_the_flags_of_an_open(FileMode mode, FileAccess access, int flags)
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(10_000);
        if (mode == FileMode.CreateNew)
        {
            Assert.True(rig.Files.Remove(PipelineRig.Path));
        }

        SftpFileStream stream = await OpenAsync(rig, mode, access);

        Assert.Equal(flags, (int)rig.Peer.Requests[Greeting].Flags);
        Assert.Equal(mode == FileMode.Truncate ? "Open FStat FSetStat=0" : "Open FStat", Asked(rig, Greeting));
        long length = mode is FileMode.CreateNew or FileMode.Create or FileMode.Truncate ? 0 : 10_000;
        Assert.Equal(length, stream.Length);
        Assert.Equal(length, rig.Files.Read(PipelineRig.Path).Length);
        Assert.Equal(mode == FileMode.Append ? length : 0, stream.Position);
        Assert.Equal(
            (access.HasFlag(FileAccess.Read), access.HasFlag(FileAccess.Write), true),
            (stream.CanRead, stream.CanWrite, stream.CanSeek)
        );
    }

    // FileStream is the judge. It looks at what it is given before it looks for the file, whose folder is not there.
    [Fact(Timeout = 30_000)]
    public async Task What_FileStream_does_not_take_is_refused_in_the_same_way()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(0);
        string nowhere = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "file");
        List<string> expected = [];
        List<string> actual = [];
        foreach (FileMode mode in Enumerable.Range(0, 8).Select(static number => (FileMode)number))
        {
            foreach (FileAccess access in Enumerable.Range(0, 5).Select(static number => (FileAccess)number))
            {
                if (Record.Exception(() => new FileStream(nowhere, mode, access).Dispose()) is ArgumentException refusal)
                {
                    expected.Add($"{mode}, {access}: {refusal.GetType().Name} for {refusal.ParamName}");
                    Exception? thrown = await Record.ExceptionAsync(() => OpenAsync(rig, mode, access));
                    actual.Add($"{mode}, {access}: {thrown?.GetType().Name} for {(thrown as ArgumentException)?.ParamName}");
                }
            }
        }

        // Two modes and two accesses that there are not, and five pairs that contradict themselves.
        Assert.Equal(27, expected.Count);
        Assert.Equal(expected, actual);
        Assert.Equal("", Asked(rig, Greeting));
    }

    // OpenSSH's server opens a directory without a complaint. What is wrong shows once the file is open, so it is closed again.
    [Fact(Timeout = 30_000)]
    public async Task A_file_that_cannot_be_used_is_closed_again()
    {
        (FileMode Mode, SftpMessageType At, Func<uint, byte[]> Answer, SftpError Reason, string Message)[] rows =
        [
            (
                FileMode.Open,
                SftpMessageType.FStat,
                static id => SftpPeerMessages.Attributes(id, new SftpAttributes { Type = SftpFileType.Directory }),
                SftpError.Failure,
                "\"/home/user/file\" is a directory."
            ),
            (
                FileMode.Append,
                SftpMessageType.FStat,
                static id => SftpPeerMessages.Attributes(id, new SftpAttributes { Type = SftpFileType.File }),
                SftpError.OperationUnsupported,
                "\"/home/user/file\" has no length that the server tells, so its end is not known."
            ),
            (
                FileMode.Open,
                SftpMessageType.FStat,
                static id => SftpPeerMessages.Status(id, SftpError.PermissionDenied),
                SftpError.PermissionDenied,
                "The server refused to read the attributes of \"/home/user/file\": permission denied."
            ),
            (
                FileMode.Truncate,
                SftpMessageType.FSetStat,
                static id => SftpPeerMessages.Status(id, SftpError.Failure),
                SftpError.Failure,
                "The server refused to set the length of \"/home/user/file\": failure."
            ),
        ];
        foreach ((FileMode mode, SftpMessageType at, Func<uint, byte[]> answer, SftpError reason, string message) in rows)
        {
            var options = new SftpServerPeerOptions
            {
                Script = request => request.Type == at ? new SftpPeerAnswer(answer(request.Id)) : null,
            };
            await using PipelineRig rig = await PipelineRig.OpenAsync(100, options);
            SftpException refusal = await Assert.ThrowsAsync<SftpException>(() => OpenAsync(rig, mode, FileAccess.Write));
            Assert.Equal(message, refusal.Message);
            Assert.Equal(reason, refusal.Reason);
            Assert.Equal(PipelineRig.Path, refusal.Path);
            Assert.Equal(0, rig.Peer.OpenHandles);
            Assert.False(rig.Session.Completion.IsCompleted);
        }
    }

    [Fact(Timeout = 30_000)]
    public async Task A_cancelled_opening_leaves_nothing_open()
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using PipelineRig rig = await PipelineRig.OpenAsync(100, Hold(SftpMessageType.FStat, held.Task));
        using var cancelling = CancellationTokenSource.CreateLinkedTokenSource(Token);

        Task<SftpFileStream> opening = OpenAsync(rig, FileMode.Open, FileAccess.Read, cancelling.Token);
        Assert.False(opening.IsCompleted);
        await cancelling.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening);
        Assert.Equal(0, rig.Peer.OpenHandles);
    }

    // Whoever wants to see the start of a file does not wait for more of it, and the server sends little in vain when he stops
    // there.
    [Fact(Timeout = 30_000)]
    public async Task A_read_gives_one_answer_at_the_most_and_looks_further_ahead_each_time()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(20 * Piece);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.Read);
        Assert.Equal(0, await stream.ReadAsync(Memory<byte>.Empty, Token));
        Assert.Empty(rig.Reads);

        byte[] buffer = new byte[100_000];
        int[] asked = new int[5];
        for (int i = 0; i < asked.Length; i++)
        {
            Assert.Equal(Piece, await stream.ReadAsync(buffer, Token));
            asked[i] = rig.Reads.Length;
        }

        // As much ahead of what was read as was read before.
        Assert.Equal([1, 2, 4, 6, 8], asked);
    }

    [Theory(Timeout = 30_000)]
    [InlineData(1_000, SftpServerHabits.None)]
    [InlineData(Piece, SftpServerHabits.AnswersOvertake)]
    [InlineData(100_000, SftpServerHabits.AnswersOvertake)]
    public async Task A_file_is_read_to_its_end_through_a_buffer_of_any_size(int size, SftpServerHabits habits)
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(1_000_000, new SftpServerPeerOptions { Habits = habits });
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.Read);

        Assert.Equal(1_000_000, await ReadToAsync(stream, size: size));
    }

    // Such files make up their bytes while they are read. -1 stands for a server that says nothing about the length.
    [Theory(Timeout = 30_000)]
    [InlineData(-1)]
    [InlineData(0)]
    public async Task A_file_whose_length_is_not_known_is_read_to_its_end(long told)
    {
        var options = new SftpServerPeerOptions
        {
            Script = request =>
                request.Type == SftpMessageType.FStat
                    ? new SftpPeerAnswer(
                        SftpPeerMessages.Attributes(request.Id, new SftpAttributes { Length = told < 0 ? null : told })
                    )
                    : null,
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(100_000, options);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.Read);

        Assert.Equal(0, stream.Length);
        Assert.Equal(100_000, await ReadToAsync(stream));
        Assert.Equal(100_000, stream.Length);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_file_that_grows_is_followed()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(1_000);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.Read);
        Assert.Equal(1_000, await ReadToAsync(stream));
        Assert.Equal(1_000, await ReadToAsync(stream));

        rig.Files.AddPattern(PipelineRig.Path, 100_000);
        Assert.Equal(100_000, await ReadToAsync(stream));
        Assert.Equal(100_000, stream.Length);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_seek_makes_the_stream_ask_only_for_what_is_not_here()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(200_000);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.Read);
        Assert.Equal(1_000, await ReadToAsync(stream, end: 1_000));
        Assert.Equal(20_000, stream.Seek(19_000, SeekOrigin.Current));
        Assert.Equal(21_000, await ReadToAsync(stream, end: 21_000));
        stream.Position = 500;
        Assert.Equal(Piece, await ReadToAsync(stream, end: Piece));
        Assert.Equal(["0+32768"], rig.Reads);

        Assert.Equal(90_000, stream.Seek(-110_000, SeekOrigin.End));
        Assert.Equal(91_000, await ReadToAsync(stream, end: 91_000));
        Assert.Equal(["0+32768", "90000+32768"], rig.Reads);
    }

    [Fact(Timeout = 30_000)]
    public async Task There_is_nothing_behind_the_end_and_no_position_before_the_start()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(1_000);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.ReadWrite);
        foreach (long position in new long[] { 1_000, 5_000, long.MaxValue })
        {
            stream.Position = position;
            Assert.Equal(0, await stream.ReadAsync(new byte[10], Token));
            Assert.Equal(position, stream.Position);
        }

        // The last offset there is has room for no byte.
        await Assert.ThrowsAsync<IOException>(() => stream.WriteAsync(new byte[1], Token).AsTask());
        Assert.Throws<IOException>(() => stream.Seek(1, SeekOrigin.Current));
        Assert.Throws<IOException>(() => stream.Seek(-1, SeekOrigin.Begin));
        Assert.Throws<IOException>(() => stream.Seek(-1_001, SeekOrigin.End));
        ArgumentOutOfRangeException negative = Assert.Throws<ArgumentOutOfRangeException>(() => stream.Position = -1);
        Assert.Equal("value", negative.ParamName);
        ArgumentException unknown = Assert.Throws<ArgumentException>(() => stream.Seek(0, (SeekOrigin)3));
        Assert.Equal("origin", unknown.ParamName);
        Assert.Equal((long.MaxValue, 1_000L), (stream.Position, stream.Length));
        Assert.Equal("Read 1000+32768 Read 5000+32768", Asked(rig, Opening));
    }

    [Fact(Timeout = 30_000)]
    public async Task A_copy_goes_from_the_position_to_the_end()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(100_000);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.Read);
        stream.Position = 10_000;
        var copy = new MemoryStream();

        await stream.CopyToAsync(copy, Token);

        Assert.Equal(90_000, copy.Length);
        Assert.True(SftpPeerFiles.IsPattern(10_000, copy.ToArray()));
        Assert.Equal(100_000, stream.Position);
    }

    // This one has room for one piece and not for two.
    [Fact(Timeout = 30_000)]
    public async Task What_the_destination_of_a_copy_did_not_take_can_still_be_read()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(100_000);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.Read);
        var small = new MemoryStream(new byte[50_000]);

        await Assert.ThrowsAsync<NotSupportedException>(() => stream.CopyToAsync(small, Token));
        Assert.Equal(Piece, stream.Position);
        Assert.Equal(100_000, await ReadToAsync(stream));
        Assert.Equal("0+32768 32768+32768 65536+32768 98304+1696 100000+32768", string.Join(' ', rig.Reads));
    }

    // One that was not read to its end holds the room of the answers that it has, but only its own.
    [Fact(Timeout = 60_000)]
    public async Task A_stream_that_nobody_reads_on_holds_up_no_other()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(
            10 * Piece,
            limits: new RemoteLimits { MaxTransferWindow = Piece }
        );
        SftpFileStream idle = await OpenAsync(rig, FileMode.Open, FileAccess.Read);
        SftpFileStream busy = await OpenAsync(rig, FileMode.Open, FileAccess.Read);

        Assert.Equal(10, await idle.ReadAsync(new byte[10], Token));
        Assert.Equal(10 * Piece, await ReadToAsync(busy));
    }

    [Fact(Timeout = 30_000)]
    public async Task No_piece_is_larger_than_the_server_takes_or_gives()
    {
        var options = new SftpServerPeerOptions
        {
            Script = static request =>
                request.Extension == "limits@openssh.com" ? LimitsOf(request, read: 1_000, write: 2_000) : null,
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(0, options);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.ReadWrite);

        await stream.WriteAsync(Pattern(0, 5_000), Token);
        await stream.FlushAsync(Token);
        stream.Position = 0;
        Assert.Equal(5_000, await ReadToAsync(stream));

        Assert.Equal("0+2000 2000+2000 4000+1000", string.Join(' ', rig.Writes));
        Assert.Equal("0+1000 1000+1000 2000+1000 3000+1000 4000+1000 5000+1000", string.Join(' ', rig.Reads));
    }

    [Fact(Timeout = 30_000)]
    public async Task A_cancelled_read_loses_nothing()
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using PipelineRig rig = await PipelineRig.OpenAsync(100_000, Hold(SftpMessageType.Read, held.Task));
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.Read);
        using var cancelling = CancellationTokenSource.CreateLinkedTokenSource(Token);

        Task<int> reading = stream.ReadAsync(new byte[10], cancelling.Token).AsTask();
        Assert.False(reading.IsCompleted);
        await cancelling.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
        held.SetResult();
        Assert.Equal(100_000, await ReadToAsync(stream));
        Assert.Equal("0+32768 32768+32768 65536+32768 98304+1696 100000+32768", string.Join(' ', rig.Reads));
    }

    [Fact(Timeout = 30_000)]
    public async Task Writes_gather_to_pieces_and_a_flush_sends_the_rest()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(0);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.Write);
        // The same array each time, because the stream has its bytes when the call is done.
        byte[] buffer = new byte[1_000];
        for (int offset = 0; offset < 100_000; offset += buffer.Length)
        {
            SftpPeerFiles.FillPattern(offset, buffer);
            await stream.WriteAsync(buffer, Token);
            Assert.Equal(offset + buffer.Length, stream.Position);
        }

        Assert.Equal("0+32768 32768+32768 65536+32768", string.Join(' ', rig.Writes));
        Assert.Equal(100_000, stream.Length);
        await stream.FlushAsync(Token);
        await stream.FlushAsync(Token);
        Assert.Equal("0+32768 32768+32768 65536+32768 98304+1696", string.Join(' ', rig.Writes));
        Assert.Equal(Pattern(0, 100_000), rig.Files.Read(PipelineRig.Path));
    }

    // Whatever asks the server for something finds the writes before it done, and so does a write that starts elsewhere: the two
    // may overlap. Only the next write goes on while the answers are still on their way.
    [Theory(Timeout = 60_000)]
    [InlineData(nameof(SftpFileStream.ReadAsync), " Read 0+32768")]
    [InlineData(nameof(SftpFileStream.CopyToAsync), " Read 0+32768 Read 32768+200 Read 32968+32768")]
    [InlineData(nameof(SftpFileStream.WriteAsync), "")]
    [InlineData(nameof(SftpFileStream.FlushAsync), "")]
    [InlineData(nameof(SftpFileStream.GetAttributesAsync), " FStat")]
    [InlineData(nameof(SftpFileStream.SetLengthAsync), " FSetStat=5")]
    [InlineData(nameof(SftpFileStream.TryGetVolumeAsync), " fstatvfs@openssh.com")]
    [InlineData(nameof(SftpFileStream.FlushToDiskAsync), " fsync@openssh.com")]
    public async Task Every_call_but_the_next_write_waits_for_the_writes_before_it(string member, string asked)
    {
        const string Written = "Write 0+32768 Write 32768+200";
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using PipelineRig rig = await PipelineRig.OpenAsync(0, Hold(SftpMessageType.Write, held.Task));
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.ReadWrite);
        await stream.WriteAsync(Pattern(0, Piece + 100), Token);
        await stream.WriteAsync(Pattern(Piece + 100, 100), Token);
        Assert.Equal(["0+32768"], rig.Writes);

        stream.Position = 0;
        Task call = CallsOf(stream, Token).Single(row => row.Member == member).Call();
        Assert.False(call.IsCompleted);
        Assert.Equal(Written, Asked(rig, Opening));
        held.SetResult();
        await call;
        Assert.Equal(Written + asked, Asked(rig, Opening));
    }

    // This server runs WRITEs in any order that it likes.
    [Fact(Timeout = 30_000)]
    public async Task What_is_written_twice_holds_what_was_written_last()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(
            0,
            new SftpServerPeerOptions { Habits = SftpServerHabits.WritesInParallel }
        );
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.Write);
        byte[] expected = new byte[4 * Piece];
        (int Offset, int Count)[] writes = [(0, 4 * Piece), (10_000, 2 * Piece), (20_000, Piece), (20_001, 1)];
        for (int i = 0; i < writes.Length; i++)
        {
            byte[] bytes = new byte[writes[i].Count];
            bytes.AsSpan().Fill((byte)(i + 1));
            bytes.CopyTo(expected, writes[i].Offset);
            stream.Position = writes[i].Offset;
            await stream.WriteAsync(bytes, Token);
        }

        await stream.FlushAsync(Token);
        Assert.Equal(expected, rig.Files.Read(PipelineRig.Path));
    }

    // What was read ahead has all the room in the stream's window, and only reading gives that back: a write that waited for it
    // would wait for ever. And it holds bytes that are not in the file any more once the file is shorter.
    [Fact(Timeout = 60_000)]
    public async Task A_write_and_a_new_length_first_give_up_what_was_read_ahead()
    {
        const int Mebibyte = 1024 * 1024;
        await using PipelineRig rig = await PipelineRig.OpenAsync(
            8 * Mebibyte,
            limits: new RemoteLimits { MaxTransferWindow = 2 * Mebibyte }
        );
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.ReadWrite);
        Assert.Equal(4 * Mebibyte, await ReadToAsync(stream, end: 4 * Mebibyte));
        byte[] written = new byte[Piece];
        written.AsSpan().Fill(0xA5);
        await stream.WriteAsync(written, Token);
        stream.Position = 4 * Mebibyte;
        byte[] back = new byte[Piece];
        await stream.ReadExactlyAsync(back, Token);
        Assert.Equal(written, back);

        Assert.Equal(5 * Mebibyte, await ReadToAsync(stream, end: 5 * Mebibyte));
        await stream.SetLengthAsync((5 * Mebibyte) + 100, Token);
        Assert.Equal((5 * Mebibyte) + 100, await ReadToAsync(stream));
        Assert.Equal((5 * Mebibyte) + 100, rig.Files.Read(PipelineRig.Path).Length);
    }

    // The bytes are not there, so nothing that the caller does with the file from then on could be right.
    [Fact(Timeout = 30_000)]
    public async Task A_refused_write_is_thrown_by_the_next_call_and_by_every_later_one()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(0, Refuse(SftpMessageType.Write));
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.ReadWrite);
        await stream.WriteAsync(Pattern(0, Piece), Token);

        SftpException refusal = await Assert.ThrowsAsync<SftpException>(() => stream.WriteAsync(new byte[1], Token).AsTask());
        Assert.Equal(
            "The server refused to write to \"/home/user/file\": failure. It says: \"No space left on device\".",
            refusal.Message
        );
        Assert.Equal(Piece, stream.Position);
        foreach (long position in new long[] { Piece, 0 })
        {
            stream.Position = position;
            foreach ((string member, Func<Task> call) in CallsOf(stream, Token))
            {
                Exception? thrown = await Record.ExceptionAsync(call);
                Assert.True(ReferenceEquals(refusal, thrown), $"{member} at {position}: {thrown}");
            }
        }

        Assert.Equal("Write 0+32768", Asked(rig, Opening));
        Assert.Same(refusal, await Record.ExceptionAsync(() => stream.DisposeAsync().AsTask().WaitAsync(Token)));
        Assert.Equal("Write 0+32768 Close", Asked(rig, Opening));
        Assert.Equal(0, rig.Peer.OpenHandles);
        Assert.False(rig.Session.Completion.IsCompleted);
    }

    // The window has room for one piece. The second one was taken whole when it waited for room, and none of the third.
    [Fact(Timeout = 30_000)]
    public async Task A_cancelled_write_says_by_the_position_how_much_it_took()
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using PipelineRig rig = await PipelineRig.OpenAsync(
            0,
            Hold(SftpMessageType.Write, held.Task),
            new RemoteLimits { MaxTransferWindow = Piece }
        );
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.Write);
        byte[] bytes = Pattern(0, 100_000);
        using var cancelling = CancellationTokenSource.CreateLinkedTokenSource(Token);

        Task writing = stream.WriteAsync(bytes, cancelling.Token).AsTask();
        Assert.False(writing.IsCompleted);
        await cancelling.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => writing);
        Assert.Equal(2 * Piece, stream.Position);

        held.SetResult();
        await stream.WriteAsync(bytes.AsMemory(2 * Piece), Token);
        await stream.FlushAsync(Token);
        Assert.Equal("0+32768 32768+32768 65536+32768 98304+1696", string.Join(' ', rig.Writes));
        Assert.Equal(bytes, rig.Files.Read(PipelineRig.Path));
    }

    [Fact(Timeout = 30_000)]
    public async Task A_call_whose_token_is_cancelled_does_nothing()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(1_000);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.ReadWrite);
        foreach ((string member, Func<Task> call) in CallsOf(stream, new CancellationToken(canceled: true)))
        {
            Exception? thrown = await Record.ExceptionAsync(call);
            Assert.True(thrown is OperationCanceledException, $"{member}: {thrown}");
        }

        Assert.Equal("", Asked(rig, Opening));
        Assert.Equal(1_000, await ReadToAsync(stream));
    }

    // Each WRITE says where the end is, as this side knows it, for a server that writes there and not where the end is. Such a
    // server would leave a gap when it did a later one and not the one before, so they go one at a time.
    [Theory(Timeout = 30_000)]
    [InlineData(SftpServerHabits.None)]
    [InlineData(SftpServerHabits.IgnoresAppend)]
    public async Task What_is_appended_goes_behind_the_end_one_piece_at_a_time(SftpServerHabits habits)
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new SftpServerPeerOptions
        {
            Habits = habits,
            Script = request => request.Type == SftpMessageType.Write ? PipelineRig.Held(request, held.Task) : null,
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(10_000, options);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Append, FileAccess.Write);
        Assert.Equal(10_000, stream.Position);

        Task writing = stream.WriteAsync(Pattern(10_000, 70_000), Token).AsTask();
        Assert.Equal(["10000+32768"], rig.Writes);
        Assert.False(writing.IsCompleted);
        held.SetResult();
        await writing;
        await stream.FlushAsync(Token);

        Assert.Equal("10000+32768 42768+32768 75536+4464", string.Join(' ', rig.Writes));
        Assert.Equal(Piece, rig.Peer.MostInFlight);
        Assert.Equal((80_000L, 80_000L), (stream.Position, stream.Length));
        Assert.Equal(Pattern(0, 80_000), rig.Files.Read(PipelineRig.Path));
    }

    [Fact(Timeout = 30_000)]
    public async Task What_a_file_held_before_it_was_appended_to_stays_as_it_is()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(10_000);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Append, FileAccess.Write);
        Assert.Throws<IOException>(() => stream.Position = 9_999);
        Assert.Throws<IOException>(() => stream.Seek(-1, SeekOrigin.Current));
        Assert.Throws<IOException>(() => stream.Seek(-1, SeekOrigin.End));
        await Assert.ThrowsAsync<IOException>(() => stream.SetLengthAsync(9_999, Token));
        Assert.Equal(10_000, stream.Position);

        // Wherever the stream stands, it writes at the end.
        stream.Position = 50_000;
        await stream.WriteAsync(Pattern(10_000, 100), Token);
        Assert.Equal(10_100, stream.Position);

        // Its own bytes may go again.
        await stream.SetLengthAsync(10_050, Token);
        await stream.WriteAsync(Pattern(10_050, 10), Token);
        await stream.FlushAsync(Token);
        Assert.Equal("Write 10000+100 FSetStat=10050 Write 10050+10", Asked(rig, Opening));
        Assert.Equal(Pattern(0, 10_060), rig.Files.Read(PipelineRig.Path));
    }

    // Another program has appended to the file as well. Some servers know a length only once the file is closed, and until then
    // they say 0: from there the stream would write over its own bytes.
    [Fact(Timeout = 30_000)]
    public async Task The_end_to_append_to_follows_the_length_that_the_server_says_but_never_back()
    {
        long told = 10_000;
        var options = new SftpServerPeerOptions
        {
            Habits = SftpServerHabits.IgnoresAppend,
            Script = request =>
                request.Type == SftpMessageType.FStat
                    ? new SftpPeerAnswer(SftpPeerMessages.Attributes(request.Id, new SftpAttributes { Length = told }))
                    : null,
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(10_000, options);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Append, FileAccess.Write);

        told = 10_500;
        Assert.Equal(10_500, (await stream.GetAttributesAsync(Token)).Length);
        Assert.Equal(10_500, stream.Length);
        await stream.WriteAsync(new byte[100], Token);
        told = 0;
        await stream.GetAttributesAsync(Token);
        await stream.WriteAsync(new byte[100], Token);
        await stream.FlushAsync(Token);

        Assert.Equal(["10500+100", "10600+100"], rig.Writes);
        Assert.Equal(10_700, stream.Position);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_file_is_cut_off_and_lengthened()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(10_000);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.ReadWrite);
        stream.Position = 8_000;
        await stream.SetLengthAsync(9_000, Token);
        Assert.Equal((9_000L, 8_000L), (stream.Length, stream.Position));
        await stream.SetLengthAsync(5_000, Token);
        Assert.Equal((5_000L, 5_000L), (stream.Length, stream.Position));
        await stream.SetLengthAsync(6_000, Token);
        Assert.Equal((6_000L, 5_000L), (stream.Length, stream.Position));

        // A write behind the end leaves a gap, and that holds zeros too.
        stream.Position = 7_000;
        await stream.WriteAsync(Pattern(7_000, 10), Token);
        await stream.FlushAsync(Token);
        byte[] expected = [.. Pattern(0, 5_000), .. new byte[2_000], .. Pattern(7_000, 10)];
        Assert.Equal(expected, rig.Files.Read(PipelineRig.Path));

        ArgumentOutOfRangeException negative = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            stream.SetLengthAsync(-1, Token)
        );
        Assert.Equal("length", negative.ParamName);
    }

    [Fact(Timeout = 30_000)]
    public async Task Each_access_has_its_directions()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(100);
        SftpFileStream reads = await OpenAsync(rig, FileMode.Open, FileAccess.Read);
        SftpFileStream writes = await OpenAsync(rig, FileMode.Open, FileAccess.Write);

        await Assert.ThrowsAsync<NotSupportedException>(() => reads.WriteAsync(new byte[1], Token).AsTask());
        await Assert.ThrowsAsync<NotSupportedException>(() => reads.SetLengthAsync(0, Token));
        await Assert.ThrowsAsync<NotSupportedException>(() => writes.ReadAsync(new byte[1], Token).AsTask());
        await Assert.ThrowsAsync<NotSupportedException>(() => writes.CopyToAsync(Stream.Null, Token));

        Assert.Equal("Open FStat", Asked(rig, Opening));
        Assert.Equal(Pattern(0, 100), rig.Files.Read(PipelineRig.Path));
    }

    // Another program has written to the file. Nothing says so until the server is asked.
    [Fact(Timeout = 30_000)]
    public async Task The_attributes_bring_the_length_up_to_date()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(1_000);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.Read);
        rig.Files.AddPattern(PipelineRig.Path, 2_000);
        Assert.Equal(1_000, stream.Length);

        SftpAttributes attributes = await stream.GetAttributesAsync(Token);
        Assert.Equal(SftpFileType.File, attributes.Type);
        Assert.Equal(2_000, attributes.Length);
        Assert.Equal(2_000, stream.Length);
    }

    [Fact(Timeout = 30_000)]
    public async Task The_server_says_how_much_room_its_disk_has_and_puts_the_file_on_it()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(100);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.Write);

        // Those of the scripted server: 10 GiB, half of them free.
        var expected = new SftpVolume
        {
            TotalBytes = 10_737_418_240,
            FreeBytes = 5_368_709_120,
            AvailableBytes = 4_831_838_208,
            TotalFiles = 655_360,
            AvailableFiles = 655_000,
            MaxNameLength = 255,
        };
        Assert.Equal(expected, await stream.TryGetVolumeAsync(Token));
        Assert.True(await stream.FlushToDiskAsync(Token));
        Assert.Equal("fstatvfs@openssh.com fsync@openssh.com", Asked(rig, Opening));
    }

    // One that does not announce them is not asked, and one that announces them all the same says so when it is.
    [Theory(Timeout = 30_000)]
    [InlineData(false, "")]
    [InlineData(true, "fstatvfs@openssh.com fsync@openssh.com")]
    public async Task A_server_that_can_do_neither_is_no_failure(bool isAnnounced, string asked)
    {
        SftpExtensions all = new SftpServerPeerOptions().Extensions;
        var options = new SftpServerPeerOptions
        {
            Extensions = isAnnounced ? all : all & ~(SftpExtensions.FStatVfs | SftpExtensions.FSync),
            Script = static request =>
                request.Extension is "fstatvfs@openssh.com" or "fsync@openssh.com"
                    ? PipelineRig.Refused(request, SftpError.OperationUnsupported)
                    : null,
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(100, options);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.Write);

        Assert.Null(await stream.TryGetVolumeAsync(Token));
        Assert.False(await stream.FlushToDiskAsync(Token));
        Assert.Equal(asked, Asked(rig, Opening));
    }

    [Fact(Timeout = 30_000)]
    public async Task A_refusal_says_what_was_refused_and_the_stream_goes_on()
    {
        bool refuses = false;
        var options = new SftpServerPeerOptions
        {
            Script = request => refuses ? PipelineRig.Refused(request, SftpError.PermissionDenied) : null,
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(1_000, options);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.ReadWrite);
        (string Operation, Func<Task> Call)[] rows =
        [
            ("read", () => stream.ReadAsync(new byte[1], Token).AsTask()),
            ("read the attributes of", () => stream.GetAttributesAsync(Token)),
            ("set the length of", () => stream.SetLengthAsync(5, Token)),
            ("describe the file system of", () => stream.TryGetVolumeAsync(Token)),
            ("flush", () => stream.FlushToDiskAsync(Token)),
        ];

        refuses = true;
        foreach ((string operation, Func<Task> call) in rows)
        {
            SftpException refusal = await Assert.ThrowsAsync<SftpException>(call);
            Assert.Equal($"The server refused to {operation} \"/home/user/file\": permission denied.", refusal.Message);
            Assert.Equal(SftpError.PermissionDenied, refusal.Reason);
        }

        refuses = false;
        Assert.Equal((1_000L, 0L), (stream.Length, stream.Position));
        Assert.Equal(1_000, await ReadToAsync(stream));
    }

    // A synchronous call that waited for the server could hold the thread that the connection needs to hear it.
    [Fact(Timeout = 30_000)]
    public async Task The_synchronous_members_name_the_asynchronous_ones()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(100);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.ReadWrite);
        (string Instead, Action Call)[] rows =
        [
            (nameof(stream.ReadAsync), () => stream.ReadExactly(new byte[1], 0, 1)),
            (nameof(stream.ReadAsync), () => _ = stream.ReadByte()),
            (nameof(stream.WriteAsync), () => stream.Write(new byte[1], 0, 1)),
            (nameof(stream.WriteAsync), () => stream.Write([1])),
            (nameof(stream.WriteAsync), () => stream.WriteByte(1)),
            (nameof(stream.FlushAsync), () => stream.Flush()),
            (nameof(stream.SetLengthAsync), () => stream.SetLength(5)),
            (nameof(stream.CopyToAsync), () => stream.CopyTo(Stream.Null)),
        ];
        foreach ((string instead, Action call) in rows)
        {
            NotSupportedException error = Assert.Throws<NotSupportedException>(call);
            Assert.EndsWith($" Use {instead}.", error.Message, StringComparison.Ordinal);
        }

        Assert.Equal("", Asked(rig, Opening));
    }

    // The overloads of older programs.
    [Fact(Timeout = 30_000)]
    public async Task Arrays_are_written_from_and_read_into_where_the_caller_says()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(0);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.ReadWrite);
        Task writing = stream.WriteAsync("[and]"u8.ToArray(), 1, 3, Token);
        await writing;
        stream.Position = 0;
        byte[] buffer = new byte[6];
        Task<int> reading = stream.ReadAsync(buffer, 2, 4, Token);
        Assert.Equal(3, await reading);
        Assert.Equal("\0\0and\0"u8, buffer);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_call_beside_another_one_is_refused_and_disturbs_nothing()
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using PipelineRig rig = await PipelineRig.OpenAsync(1_000, Hold(SftpMessageType.Read, held.Task));
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.ReadWrite);
        Task<int> reading = stream.ReadAsync(new byte[10], Token).AsTask();
        foreach ((string member, Func<Task> call) in CallsOf(stream, Token))
        {
            Exception? thrown = await Record.ExceptionAsync(call);
            Assert.True(thrown?.GetType() == typeof(InvalidOperationException), $"{member}: {thrown}");
        }

        Assert.Throws<InvalidOperationException>(() => stream.Position = 5);
        Assert.Throws<InvalidOperationException>(() => stream.Seek(5, SeekOrigin.Begin));
        Assert.Equal((0L, 1_000L), (stream.Position, stream.Length));
        held.SetResult();
        Assert.Equal(10, await reading);
        Assert.Equal(1_000, await ReadToAsync(stream));
        Assert.Equal("Read 0+1000 Read 1000+32768", Asked(rig, Opening));
    }

    [Fact(Timeout = 30_000)]
    public async Task The_end_of_a_stream_waits_for_the_call_that_is_under_way()
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using PipelineRig rig = await PipelineRig.OpenAsync(1_000, Hold(SftpMessageType.Read, held.Task));
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.Read);
        Task<int> reading = stream.ReadAsync(new byte[10], Token).AsTask();

        Task disposing = stream.DisposeAsync().AsTask();
        Assert.False(disposing.IsCompleted);
        Assert.Equal("Read 0+1000", Asked(rig, Opening));
        held.SetResult();
        Assert.Equal(10, await reading);
        await disposing.WaitAsync(Token);
        Assert.Equal("Read 0+1000 Close", Asked(rig, Opening));
    }

    // The copy of a long file would hold it up until the last byte has arrived.
    [Fact(Timeout = 60_000)]
    public async Task A_copy_goes_no_further_once_its_stream_is_disposed()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(10 * Piece);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.Read);
        Task disposing = Task.CompletedTask;
        var copy = new SftpPatternStream(
            10 * Piece,
            position =>
            {
                if (position == Piece)
                {
                    disposing = stream.DisposeAsync().AsTask();
                }
            }
        );

        await Assert.ThrowsAsync<ObjectDisposedException>(() => stream.CopyToAsync(copy, Token));
        await disposing.WaitAsync(Token);
        Assert.Equal("Read 0+32768 Read 32768+32768 Close", Asked(rig, Opening));
    }

    // Some servers write to their store only when a file is closed, and say only then that it is full.
    [Fact(Timeout = 30_000)]
    public async Task The_end_of_a_stream_waits_for_the_answer_to_the_close_and_throws_a_refusal()
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new SftpServerPeerOptions
        {
            Script = request =>
                request.Type == SftpMessageType.Close
                    ? PipelineRig.Refused(request, SftpError.Failure, DiskFull) with
                    {
                        After = held.Task,
                    }
                    : null,
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(0, options);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.Write);
        await stream.WriteAsync(new byte[100], Token);

        Task disposing = stream.DisposeAsync().AsTask();
        Assert.False(disposing.IsCompleted);
        held.SetResult();
        SftpException refusal = await Assert.ThrowsAsync<SftpException>(() => disposing.WaitAsync(Token));
        Assert.Equal(
            "The server refused to close \"/home/user/file\": failure. It says: \"No space left on device\".",
            refusal.Message
        );
        Assert.Equal("Write 0+100 Close", Asked(rig, Opening));
    }

    [Fact(Timeout = 30_000)]
    public async Task A_disposed_stream_does_nothing_any_more()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(100);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.ReadWrite);
        await stream.DisposeAsync().AsTask().WaitAsync(Token);
        await stream.DisposeAsync();
        stream.Dispose();

        Assert.Equal((false, false, false), (stream.CanRead, stream.CanWrite, stream.CanSeek));
        foreach ((string member, Func<Task> call) in CallsOf(stream, Token))
        {
            Exception? thrown = await Record.ExceptionAsync(call);
            Assert.True(thrown is ObjectDisposedException, $"{member}: {thrown}");
        }

        Assert.Throws<ObjectDisposedException>(() => stream.Length);
        Assert.Throws<ObjectDisposedException>(() => stream.Position);
        Assert.Throws<ObjectDisposedException>(() => stream.Position = 0);
        Assert.Throws<ObjectDisposedException>(() => stream.Seek(0, SeekOrigin.Begin));
        Assert.Equal("Close", Asked(rig, Opening));
    }

    [Fact(Timeout = 60_000)]
    public async Task A_synchronous_dispose_waits_for_nothing()
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type == SftpMessageType.Close)
                {
                    closed.SetResult();
                }

                return request.Type == SftpMessageType.Write ? PipelineRig.Held(request, held.Task) : null;
            },
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(0, options);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.Write);
        await stream.WriteAsync(new byte[100], Token);

        stream.Dispose();
        Assert.Equal("Write 0+100", Asked(rig, Opening));

        // The server closes the file once it has the bytes.
        held.SetResult();
        await closed.Task.WaitAsync(Token);
        Assert.Equal("Write 0+100 Close", Asked(rig, Opening));
    }

    // Nothing is read here, so with Read the server refuses nothing.
    [Theory(Timeout = 30_000)]
    [InlineData(SftpMessageType.Read, 0)]
    [InlineData(SftpMessageType.Write, 1)]
    [InlineData(SftpMessageType.Close, 1)]
    public async Task A_synchronous_dispose_sends_the_rest_and_the_log_hears_of_a_refusal(SftpMessageType refused, int warnings)
    {
        var logger = new RecordingLogger();
        await using PipelineRig rig = await PipelineRig.OpenAsync(0, Refuse(refused), logger: logger);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.Write);
        await stream.WriteAsync(new byte[100], Token);

        stream.Dispose();

        Assert.Equal("Write 0+100 Close", Asked(rig, Opening));
        string[] heard = WarningsOf(logger);
        Assert.Equal(warnings, heard.Length);
        Assert.All(heard, static line => Assert.Contains(DiskFull, line, StringComparison.Ordinal));
    }

    // The session has ended before. What the server has is not lost with it.
    [Theory(Timeout = 30_000)]
    [InlineData(0, false, 0)]
    [InlineData(100, true, 0)]
    [InlineData(100, false, 1)]
    public async Task A_synchronous_dispose_warns_of_bytes_that_may_be_lost(int count, bool isFlushed, int warnings)
    {
        var logger = new RecordingLogger();
        await using PipelineRig rig = await PipelineRig.OpenAsync(0, logger: logger);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.Write);
        await stream.WriteAsync(new byte[count], Token);
        if (isFlushed)
        {
            await stream.FlushAsync(Token);
        }

        rig.Peer.End(new RemoteConnectionException("The cable was cut.", isTransient: false));
        stream.Dispose();

        string[] heard = WarningsOf(logger);
        Assert.Equal(warnings, heard.Length);
        Assert.All(heard, static line => Assert.Contains("The cable was cut.", line, StringComparison.Ordinal));
    }

    // Nobody can say whether the last bytes have arrived.
    [Fact(Timeout = 30_000)]
    public async Task The_end_of_the_session_is_thrown_by_every_call()
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(100);
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.ReadWrite);
        await stream.WriteAsync(new byte[10], Token);
        var cause = new RemoteConnectionException("The cable was cut.", isTransient: false);
        rig.Peer.End(cause);

        foreach ((string member, Func<Task> call) in CallsOf(stream, Token))
        {
            Exception? thrown = await Record.ExceptionAsync(call);
            Assert.True(ReferenceEquals(cause, thrown), $"{member}: {thrown}");
        }

        Assert.Same(cause, await Record.ExceptionAsync(() => stream.DisposeAsync().AsTask().WaitAsync(Token)));
    }

    // A program may call a stream that has failed again and again. All its calls get the one exception, whose trace would grow
    // with each of them if one added to it. The bound leaves room for frames that change when the JIT optimizes a method.
    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_trace_of_a_failure_does_not_grow_with_the_calls(bool isEnd)
    {
        await using PipelineRig rig = await PipelineRig.OpenAsync(0, Refuse(SftpMessageType.Write));
        SftpFileStream stream = await OpenAsync(rig, FileMode.Open, FileAccess.ReadWrite);
        await stream.WriteAsync(Pattern(0, Piece), Token);
        if (isEnd)
        {
            rig.Peer.End(new RemoteConnectionException("The cable was cut.", isTransient: false));
        }

        Exception? failure = await Record.ExceptionAsync(() => stream.FlushAsync(Token));
        Assert.IsAssignableFrom<RemoteException>(failure);
        var wrong = new List<string>();
        foreach ((string member, Func<Task> call) in CallsOf(stream, Token))
        {
            int few = await TraceAfterAsync(call, 10);
            int many = await TraceAfterAsync(call, 100);
            if (many > 2 * few)
            {
                wrong.Add($"{member}: {few} characters, then {many}");
            }
        }

        Assert.Empty(wrong);

        async Task<int> TraceAfterAsync(Func<Task> call, int calls)
        {
            for (int i = 0; i < calls; i++)
            {
                Assert.Same(failure, await Record.ExceptionAsync(call));
            }

            return failure!.StackTrace!.Length;
        }
    }

    // The end of a stream takes no token. A server that never answers the CLOSE holds it up until the client is disposed.
    [Fact(Timeout = 60_000)]
    public async Task A_stream_whose_client_is_disposed_says_so()
    {
        var options = new SftpServerPeerOptions
        {
            Script = static request => request.Type == SftpMessageType.Close ? new SftpPeerAnswer() : null,
        };
        await using PipelineRig rig = await PipelineRig.OpenAsync(100, options);
        SftpFileStream open = await OpenAsync(rig, FileMode.Open, FileAccess.ReadWrite);
        SftpFileStream closing = await OpenAsync(rig, FileMode.Open, FileAccess.Read);
        Task disposing = closing.DisposeAsync().AsTask();
        Assert.False(disposing.IsCompleted);

        await rig.Session.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => disposing.WaitAsync(Token));
        ObjectDisposedException late = await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            open.ReadAsync(new byte[10], Token).AsTask()
        );
        Assert.Equal(nameof(SftpClient), late.ObjectName);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => open.DisposeAsync().AsTask().WaitAsync(Token));
    }

    private static Task<SftpFileStream> OpenAsync(
        PipelineRig rig,
        FileMode mode,
        FileAccess access,
        CancellationToken? cancellationToken = null
    ) => SftpFileStream.OpenAsync(rig.Session, PipelineRig.Path, mode, access, cancellationToken ?? Token);

    // Every member that does something with the file.
    private static (string Member, Func<Task> Call)[] CallsOf(SftpFileStream stream, CancellationToken cancellationToken) =>
        [
            (nameof(stream.ReadAsync), () => stream.ReadAsync(new byte[10], cancellationToken).AsTask()),
            (nameof(stream.CopyToAsync), () => stream.CopyToAsync(Stream.Null, cancellationToken)),
            (nameof(stream.WriteAsync), () => stream.WriteAsync(new byte[10], cancellationToken).AsTask()),
            (nameof(stream.FlushAsync), () => stream.FlushAsync(cancellationToken)),
            (nameof(stream.GetAttributesAsync), () => stream.GetAttributesAsync(cancellationToken)),
            (nameof(stream.SetLengthAsync), () => stream.SetLengthAsync(5, cancellationToken)),
            (nameof(stream.TryGetVolumeAsync), () => stream.TryGetVolumeAsync(cancellationToken)),
            (nameof(stream.FlushToDiskAsync), () => stream.FlushToDiskAsync(cancellationToken)),
        ];

    // What the client has asked the server for, without so many requests at the start.
    private static string Asked(PipelineRig rig, int without) =>
        string.Join(' ', rig.Peer.Requests.Skip(without).Select(Describe));

    private static string Describe(SftpPeerRequest request) =>
        request.Type switch
        {
            SftpMessageType.Read or SftpMessageType.Write => $"{request.Type} {request.Offset}+{request.Length}",
            SftpMessageType.FSetStat => $"{request.Type}={request.Changes.Size}",
            SftpMessageType.Extended => request.Extension ?? "",
            _ => $"{request.Type}",
        };

    private static string[] WarningsOf(RecordingLogger logger) =>
        [.. logger.Lines.Where(static line => line.StartsWith("Warning: ", StringComparison.Ordinal))];

    private static byte[] Pattern(long offset, int count)
    {
        byte[] bytes = new byte[count];
        SftpPeerFiles.FillPattern(offset, bytes);
        return bytes;
    }

    private static SftpServerPeerOptions Hold(SftpMessageType type, Task until) =>
        new() { Script = request => request.Type == type ? PipelineRig.Held(request, until) : null };

    private static SftpServerPeerOptions Refuse(SftpMessageType type) =>
        new() { Script = request => request.Type == type ? PipelineRig.Refused(request, SftpError.Failure, DiskFull) : null };

    // The answer of a server that takes and gives so many bytes at a time. Before them stands the longest message, and behind
    // them the most open files, where 0 says nothing.
    private static SftpPeerAnswer LimitsOf(SftpPeerRequest request, ulong read, ulong write)
    {
        ulong[] numbers = [262_144, read, write, 0];
        byte[] body = new byte[numbers.Length * sizeof(ulong)];
        for (int i = 0; i < numbers.Length; i++)
        {
            BinaryPrimitives.WriteUInt64BigEndian(body.AsSpan(i * sizeof(ulong)), numbers[i]);
        }

        return new SftpPeerAnswer(SftpPeerMessages.Message(SftpMessageType.ExtendedReply, request.Id, body));
    }

    // Reads on from where the stream stands, up to `end` or to the end of the file, and says how far it came. Every byte is held
    // against the file's pattern.
    private static async Task<long> ReadToAsync(SftpFileStream stream, long end = long.MaxValue, int size = 100_000)
    {
        byte[] buffer = new byte[size];
        while (stream.Position < end)
        {
            long start = stream.Position;
            int count = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(size, end - start)), Token);
            if (count == 0)
            {
                break;
            }

            Assert.Equal(start + count, stream.Position);
            Assert.True(SftpPeerFiles.IsPattern(start, buffer.AsSpan(0, count)), $"The stream gave something else at {start}.");
        }

        return stream.Position;
    }
}
