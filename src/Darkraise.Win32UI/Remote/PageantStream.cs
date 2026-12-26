using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Threading.Channels;
using Darkraise.Remote;

namespace Darkraise.Win32UI.Remote;

// Agent messages over a transport that takes one whole request and gives one whole answer, both with their length in front. It
// gathers what is written into requests, runs one exchange for each inside the write that completes it, and hands the answers to
// the reader. What the bytes mean is the business of core's agent client.
//
// One read and one write may wait at once, a read also before the first write. After an exchange that failed or was cancelled the
// two sides may be out of step, so the stream is over: a read gets what was answered before and then 0, a write throws an
// ObjectDisposedException. Disposing it ends both at once, also while the transport still works on a request.
[Experimental("DRREMOTE001")]
internal sealed class PageantStream(Func<ReadOnlyMemory<byte>, CancellationToken, Task<byte[]>> exchange) : Stream
{
    internal const int LengthSize = sizeof(uint);

    // Of a message without its length: Pageant's shared memory holds both.
    private const int MaxLength = PageantWindow.MaxMessage - LengthSize;

    // What was answered and not read yet. Its end wakes a reader that waits, on a thread of the pool and never inside the call
    // that ends it.
    private readonly Channel<byte[]> _answers = Channel.CreateUnbounded<byte[]>();

    // Ends the write that waits for an answer. It is not disposed, because a write may be about to link itself to it, and
    // without a timer it holds nothing but memory.
    private readonly CancellationTokenSource _closing = new();

    // The length in front of the next request, as far as it was written.
    private readonly byte[] _length = new byte[LengthSize];

    // The request that is being gathered, its length in front; null until that is known. Each has an array of its own, which is
    // never used again: the transport may still read it when nobody waits for the answer any more.
    private byte[]? _request;

    // How many bytes of the length, or once that is known of the whole request, are there.
    private int _gathered;

    // The rest of the answer that the reader is at.
    private ReadOnlyMemory<byte> _answer;

    // Set by a write that failed, and read by the next one.
    private bool _isOver;

    private int _disposed;

    public override bool CanRead => !IsDisposed;

    public override bool CanWrite => !IsDisposed;

    public override bool CanSeek => false;

    public override long Length => throw NotSeekable();

    public override long Position
    {
        get => throw NotSeekable();
        set => throw NotSeekable();
    }

    private bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    // The length that stands in front of a message, or a RemoteProtocolException, before anything is sized from it.
    internal static int ReadLength(ReadOnlySpan<byte> message, string what)
    {
        uint length = BinaryPrimitives.ReadUInt32BigEndian(message);
        if (length is 0 or > MaxLength)
        {
            throw new RemoteProtocolException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{what} has {length} bytes, and a message has from 1 to {MaxLength}."
                )
            );
        }

        return (int)length;
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (buffer.IsEmpty)
        {
            return 0;
        }

        while (_answer.IsEmpty)
        {
            if (!await _answers.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return 0;
            }

            if (_answers.Reader.TryRead(out byte[]? next))
            {
                _answer = next;
            }
        }

        int count = Math.Min(buffer.Length, _answer.Length);
        _answer[..count].CopyTo(buffer);
        _answer = _answer[count..];
        return count;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ValidateBufferArguments(buffer, offset, count);
        return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(IsDisposed || _isOver, this);
        cancellationToken.ThrowIfCancellationRequested();
        while (!buffer.IsEmpty)
        {
            buffer = buffer[Gather(buffer.Span)..];
            if (_request is { } request && _gathered == request.Length)
            {
                _request = null;
                _gathered = 0;
                await ExchangeAsync(request, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ValidateBufferArguments(buffer, offset, count);
        return WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    public override void Flush() { }

    // Nothing is held back that a request could be made of.
    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public override int Read(byte[] buffer, int offset, int count) => throw NotSynchronous(nameof(ReadAsync));

    public override void Write(byte[] buffer, int offset, int count) => throw NotSynchronous(nameof(WriteAsync));

    public override long Seek(long offset, SeekOrigin origin) => throw NotSeekable();

    public override void SetLength(long value) => throw NotSeekable();

    // DisposeAsync of the base class comes here as well.
    protected override void Dispose(bool disposing)
    {
        if (disposing && Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _answers.Writer.TryComplete(new ObjectDisposedException(GetType().FullName));

            // Cancel would run what waits for the write inside this call.
            _ = _closing.CancelAsync();
        }

        base.Dispose(disposing);
    }

    // Takes bytes of one request, never of the next one, and returns how many.
    private int Gather(ReadOnlySpan<byte> bytes)
    {
        byte[] target = _request ?? _length;
        int count = Math.Min(target.Length - _gathered, bytes.Length);
        bytes[..count].CopyTo(target.AsSpan(_gathered));
        _gathered += count;
        if (_request is null && _gathered == LengthSize)
        {
            try
            {
                _request = new byte[LengthSize + ReadLength(_length, "The request for Pageant")];
            }
            catch (RemoteProtocolException)
            {
                End();
                throw;
            }

            _length.CopyTo(_request, 0);
        }

        return count;
    }

    private async ValueTask ExchangeAsync(byte[] request, CancellationToken cancellationToken)
    {
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _closing.Token);
        Task<byte[]>? exchanging = null;
        try
        {
            ending.Token.ThrowIfCancellationRequested();
            exchanging = exchange(request, ending.Token);

            // The transport need not look at its token, and Pageant's cannot.
            byte[] answer = await exchanging.WaitAsync(ending.Token).ConfigureAwait(false);
            ObjectDisposedException.ThrowIf(!_answers.Writer.TryWrite(answer), this);
        }
        catch (Exception)
        {
            End();
            if (exchanging is not null)
            {
                ObserveLater(exchanging);
            }

            ObjectDisposedException.ThrowIf(IsDisposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            throw;
        }
    }

    private void End()
    {
        _isOver = true;
        _answers.Writer.TryComplete();
    }

    // For an exchange that fails when nobody waits for it any more.
    private static void ObserveLater(Task task) =>
        _ = task.ContinueWith(
            static ended => _ = ended.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );

    private static NotSupportedException NotSeekable() => new("This stream has no position and no length.");

    private static NotSupportedException NotSynchronous(string instead) =>
        new($"This stream has no synchronous reads and writes. Use {instead}.");
}
