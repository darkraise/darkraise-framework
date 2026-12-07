using System.Text;
using Darkraise.Mailing;

namespace Darkraise.Tests.Mailing;

public sealed class SmtpReplyReaderTests
{
    private const string ConnectionClosed = "Connection closed unexpectedly.";

    private const string LineTooLong = "SMTP reply line exceeded 4096 bytes.";

    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(3);

    [Fact]
    public async Task Lines_end_at_crlf_or_lf()
    {
        var reader = Reader("250-first\r\n250 second\nlast\r\n");

        Assert.Equal("250-first", await reader.ReadLineAsync(CancellationToken.None));
        Assert.Equal("250 second", await reader.ReadLineAsync(CancellationToken.None));
        Assert.Equal("last", await reader.ReadLineAsync(CancellationToken.None));

        Assert.Equal("a\rb", await Reader("a\rb\r\n").ReadLineAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_line_split_across_reads_is_returned_whole()
    {
        var split = new SmtpReplyReader(Chunked("250 split across reads\r\n", 1));
        Assert.Equal("250 split across reads", await split.ReadLineAsync(CancellationToken.None));

        var accented = new SmtpReplyReader(Chunked("250 café ok\r\n", 1));
        Assert.Equal("250 café ok", await accented.ReadLineAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("after-a-line")]
    [InlineData("partial")]
    public async Task The_end_of_the_stream_throws(string row)
    {
        var reader = Reader(
            row switch
            {
                "empty" => "",
                "after-a-line" => "250 OK\r\n",
                _ => "250 partial",
            }
        );
        if (row == "after-a-line")
            Assert.Equal("250 OK", await reader.ReadLineAsync(CancellationToken.None));

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            reader.ReadLineAsync(CancellationToken.None).AsTask()
        );

        Assert.Equal(ConnectionClosed, thrown.Message);
    }

    [Fact]
    public async Task A_line_may_hold_4096_bytes()
    {
        foreach (var lineEnd in new[] { "\r\n", "\n" })
        {
            var longest = await Reader(new string('a', 4096) + lineEnd).ReadLineAsync(CancellationToken.None);
            Assert.Equal(new string('a', 4096), longest);

            var tooLong = Reader(new string('a', 4097) + lineEnd);
            var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                tooLong.ReadLineAsync(CancellationToken.None).AsTask()
            );
            Assert.Equal(LineTooLong, thrown.Message);
        }
    }

    [Fact]
    public async Task A_line_past_the_limit_throws_without_another_read()
    {
        var reads = 0;
        var stalled = new ScriptedStream(
            (buffer, _) =>
            {
                if (++reads > 1)
                    throw new IOException("The reader asked for more after 4,097 bytes without a line end.");

                buffer.Span[..4097].Fill((byte)'a');
                return ValueTask.FromResult(4097);
            }
        );
        var reader = new SmtpReplyReader(stalled);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            reader.ReadLineAsync(CancellationToken.None).AsTask()
        );

        Assert.Equal(LineTooLong, thrown.Message);

        var carriageReturnLast = new SmtpReplyReader(Chunked(new string('a', 4096) + "\r\n", 4097));
        Assert.Equal(new string('a', 4096), await carriageReturnLast.ReadLineAsync(CancellationToken.None));
    }

    [Fact]
    public async Task An_endless_line_throws_after_at_most_8192_bytes()
    {
        var endless = new ScriptedStream(
            (buffer, _) =>
            {
                var count = Math.Min(buffer.Length, 1000);
                buffer.Span[..count].Fill((byte)'a');
                return ValueTask.FromResult(count);
            }
        );
        var reader = new SmtpReplyReader(endless);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            reader.ReadLineAsync(CancellationToken.None).AsTask()
        );

        Assert.Equal(LineTooLong, thrown.Message);
        Assert.True(endless.BytesRead <= 8192, $"The reader took {endless.BytesRead} bytes from the stream.");
    }

    [Fact]
    public async Task HasBufferedData_reports_bytes_beyond_the_line_returned()
    {
        var injected = Reader("220 Ready\r\n250 injected\r\n");
        Assert.False(injected.HasBufferedData);

        Assert.Equal("220 Ready", await injected.ReadLineAsync(CancellationToken.None));
        Assert.True(injected.HasBufferedData);

        Assert.Equal("250 injected", await injected.ReadLineAsync(CancellationToken.None));
        Assert.False(injected.HasBufferedData);

        var alone = Reader("220 Ready\r\n");
        Assert.Equal("220 Ready", await alone.ReadLineAsync(CancellationToken.None));
        Assert.False(alone.HasBufferedData);
    }

    [Fact]
    public async Task A_cancelled_token_cancels_the_read()
    {
        var stalled = new ScriptedStream(
            async (_, token) =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return 0;
            }
        );
        var reader = new SmtpReplyReader(stalled);
        using var caller = new CancellationTokenSource();

        var pending = reader.ReadLineAsync(caller.Token).AsTask();
        Assert.False(pending.IsCompleted);
        await caller.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(Guard));
    }

    private static SmtpReplyReader Reader(string text) => new(new MemoryStream(Encoding.UTF8.GetBytes(text)));

    private static ScriptedStream Chunked(string text, int chunk)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var position = 0;
        return new ScriptedStream(
            (buffer, _) =>
            {
                var count = Math.Min(Math.Min(chunk, buffer.Length), bytes.Length - position);
                bytes.AsSpan(position, count).CopyTo(buffer.Span);
                position += count;
                return ValueTask.FromResult(count);
            }
        );
    }

    private sealed class ScriptedStream(Func<Memory<byte>, CancellationToken, ValueTask<int>> read) : Stream
    {
        public int BytesRead { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var count = await read(buffer, cancellationToken);
            BytesRead += count;
            return count;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
