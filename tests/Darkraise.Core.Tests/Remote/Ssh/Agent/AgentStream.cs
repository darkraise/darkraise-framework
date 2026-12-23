using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Threading.Channels;

namespace Darkraise.Tests.Remote.Ssh.Agent;

// The client's end of a connection to an agent, in memory. The test is the agent: it takes the requests the client wrote and
// sends bytes back, or gives a script that answers each request inside the write that completes it. Then every read finds its
// bytes, and a call of the client runs to its end on the thread that makes it. With `endsReadsInline` what waits for a read goes
// on inside the call that ends the read, and has done all it can when that call returns.
internal sealed class AgentStream(Func<byte[], byte[]>? script = null, bool endsReadsInline = false) : Stream
{
    private readonly Channel<byte[]> _requests = Channel.CreateUnbounded<byte[]>();
    private readonly Channel<byte[]> _arriving = Channel.CreateUnbounded<byte[]>(
        new UnboundedChannelOptions { AllowSynchronousContinuations = endsReadsInline }
    );
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<byte> _written = [];
    private bool _holdsBack;
    private int _taken;
    private ReadOnlyMemory<byte> _arrived;

    // The most that one read returns.
    public int ReadSize { get; init; } = int.MaxValue;

    // Nothing makes a stream from outside the module look at its token.
    public bool IgnoresToken { get; init; }

    public Exception? WriteError { get; init; }

    public Exception? CloseError { get; init; }

    // How a read ends that still waits when the stream is closed. A socket's ends as one of a disposed object. With null it goes
    // on waiting.
    public Exception? PendingError { get; init; } = new ObjectDisposedException(nameof(AgentStream));

    // Where the last read puts its bytes.
    public Memory<byte> Destination { get; private set; }

    // What the stream waits for before it is done with closing.
    public Task Closing { get; init; } = Task.CompletedTask;

    // Completes when the client lets go of the stream.
    public Task Closed => _closed.Task;

    // Every byte the client has written.
    public byte[] Written => [.. _written];

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    // The next request without its length, as soon as it is whole.
    public async Task<byte[]> ReceiveAsync(CancellationToken cancellationToken) =>
        await _requests.Reader.ReadAsync(cancellationToken);

    public void Send(byte[] bytes) => Assert.True(_arriving.Writer.TryWrite(bytes), "the client has closed the connection");

    // The agent hangs up, or the connection breaks, behind what was sent.
    public void End(Exception? error = null) => _arriving.Writer.TryComplete(error);

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested && !IgnoresToken)
        {
            return ValueTask.FromCanceled(cancellationToken);
        }

        if (WriteError is not null)
        {
            return ValueTask.FromException(WriteError);
        }

        _written.AddRange(buffer.Span);
        _holdsBack = true;
        while (_written.Count - _taken >= 4)
        {
            ReadOnlySpan<byte> pending = CollectionsMarshal.AsSpan(_written)[_taken..];
            int size = 4 + BinaryPrimitives.ReadInt32BigEndian(pending);
            if (pending.Length < size)
            {
                break;
            }

            byte[] request = pending[4..size].ToArray();
            _taken += size;
            _requests.Writer.TryWrite(request);
            if (script is not null)
            {
                Send(RecordedAgent.Message(script(request)));
            }
        }

        return ValueTask.CompletedTask;
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        // A stream with a buffer would hold the request back, and the client would wait for ever.
        if (_holdsBack)
        {
            throw new InvalidOperationException("The client reads before it has flushed its request.");
        }

        Destination = buffer;
        CancellationToken token = IgnoresToken ? CancellationToken.None : cancellationToken;
        while (_arrived.IsEmpty)
        {
            if (!await _arriving.Reader.WaitToReadAsync(token))
            {
                return 0;
            }

            if (_arriving.Reader.TryRead(out byte[]? bytes))
            {
                _arrived = bytes;
            }
        }

        int count = Math.Min(Math.Min(buffer.Length, ReadSize), _arrived.Length);
        _arrived[..count].CopyTo(buffer);
        _arrived = _arrived[count..];
        return count;
    }

    public override Task FlushAsync(CancellationToken cancellationToken)
    {
        _holdsBack = false;
        return Task.CompletedTask;
    }

    public override void Flush() { }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await Closing;
    }

    protected override void Dispose(bool disposing)
    {
        _closed.TrySetResult();
        if (PendingError is not null)
        {
            _arriving.Writer.TryComplete(PendingError);
        }

        base.Dispose(disposing);
        if (CloseError is not null)
        {
            throw CloseError;
        }
    }
}
