namespace Darkraise.Web.Networking;

/// <summary>
/// The body of an answer: a read that fails throws a <see cref="NetworkBodyException"/> and nothing else, waits no longer than
/// the idle limit, and ends with the request's own token.
/// </summary>
internal sealed class AnswerBody(Stream content, IDisposable owner, PageExchange exchange, string server) : Stream
{
    private readonly Lock _gate = new();
    private NetworkBodyException? _failure;
    private bool _isReading;
    private bool _isDisposed;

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
        exchange.ThrowIfCancelled();
        lock (_gate)
        {
            if (_failure is not null || _isDisposed)
                throw Again();
            if (_isReading)
                throw new InvalidOperationException("The body is read by one reader at a time.");
            _isReading = true;
        }
        CancellationTokenRegistration byReader = cancellationToken.UnsafeRegister(
            static ended => ((PageExchange)ended!).Stop(),
            exchange
        );
        exchange.StartRead();
        try
        {
            return await content.ReadAsync(buffer, exchange.Token).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            Fail(error);
            cancellationToken.ThrowIfCancellationRequested();
            exchange.ThrowIfCancelled();
            throw Again();
        }
        finally
        {
            exchange.EndRead();
            byReader.Dispose();
            EndRead();
        }
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count) =>
        ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override void Flush() { }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        bool isFirst;
        bool isReading;
        lock (_gate)
        {
            isFirst = disposing && !_isDisposed;
            isReading = _isReading;
            _isDisposed |= disposing;
        }
        // A connection whose read is still running must not go back to the others: the read ends first, and then closes it.
        if (isFirst && isReading)
            exchange.Stop();
        else if (isFirst)
            Close(content, owner, exchange);
        base.Dispose(disposing);
    }

    private static void Close(Stream content, IDisposable owner, PageExchange exchange)
    {
        content.Dispose();
        owner.Dispose();
        exchange.Dispose();
    }

    private void EndRead()
    {
        bool isDisposed;
        lock (_gate)
        {
            _isReading = false;
            isDisposed = _isDisposed;
        }
        if (isDisposed)
            Close(content, owner, exchange);
    }

    private void Fail(Exception error)
    {
        PageNetworkException fault =
            exchange.IsTimedOut ? PageFault.TimedOut(server)
            // What the decompression of brotli throws for data that is none.
            : error is InvalidOperationException ? PageFault.Of(new InvalidDataException(null, error), server)
            : PageFault.Of(error, server);
        lock (_gate)
            _failure = _isDisposed ? null : new NetworkBodyException(fault.Failure, fault.Message, error);
    }

    private NetworkBodyException Again() =>
        _failure is { } failure
            ? new NetworkBodyException(failure.Failure, failure.Message, failure.InnerException)
            : new NetworkBodyException(NetworkFailure.ConnectionLost, "The answer was closed before its end.");
}
