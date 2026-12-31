using System.Net;
using System.Text;

namespace Darkraise.Tests.Llm.Http;

// The body of a response that arrives in pieces: each read gives at most so many bytes, so a line, an event or a letter can be cut
// anywhere. After the last piece the body ends, breaks off or falls silent.
internal sealed class StreamFixture : HttpContent
{
    private readonly byte[] _body;
    private readonly int _pieceBytes;
    private readonly Func<CancellationToken, ValueTask> _end;
    private readonly Func<CancellationToken, ValueTask> _pause;

    public StreamFixture(
        string body,
        int pieceBytes = int.MaxValue,
        string? mediaType = "text/event-stream",
        Func<CancellationToken, ValueTask>? end = null,
        Func<CancellationToken, ValueTask>? pause = null
    )
    {
        _body = Encoding.UTF8.GetBytes(body);
        _pieceBytes = pieceBytes;
        _end = end ?? (_ => ValueTask.CompletedTask);
        _pause = pause ?? (_ => ValueTask.CompletedTask);
        if (mediaType is not null)
            Headers.TryAddWithoutValidation("Content-Type", mediaType);
    }

    // Whether the reader has let go of the response, which closes the connection.
    public bool IsClosed { get; private set; }

    public static ValueTask BreakOff(CancellationToken cancellationToken) =>
        throw new HttpIOException(HttpRequestError.ResponseEnded, "The scripted connection breaks here.");

    public static async ValueTask FallSilent(CancellationToken cancellationToken) =>
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);

    protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult<Stream>(new Pieces(this));

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        throw new InvalidOperationException("The whole response is buffered, so its pieces do not arrive one by one.");

    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }

    private sealed class Pieces(StreamFixture fixture) : Stream
    {
        private int _offset;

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
            cancellationToken.ThrowIfCancellationRequested();
            var rest = fixture._body.AsMemory(_offset);
            if (rest.IsEmpty)
            {
                await fixture._end(cancellationToken);
                return 0;
            }

            await fixture._pause(cancellationToken);
            var count = Math.Min(Math.Min(rest.Length, buffer.Length), fixture._pieceBytes);
            rest[..count].CopyTo(buffer);
            _offset += count;
            return count;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            fixture.IsClosed = true;
            base.Dispose(disposing);
        }
    }
}
