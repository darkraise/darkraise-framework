using System.Buffers;
using System.Runtime.ExceptionServices;

namespace Darkraise.Net.Http.Internal;

/// <summary>
/// Owns a response body's deadline source. A finite read timeout also bounds each individual read,
/// so a stalled body fails while a slow but progressing one does not.
/// </summary>
internal sealed class DeadlineReadStream(
    Stream inner,
    CancellationTokenSource deadline,
    TimeSpan readTimeout,
    TimeProvider timeProvider
) : Stream
{
    public DeadlineReadStream(Stream inner, CancellationTokenSource deadline)
        : this(inner, deadline, Timeout.InfiniteTimeSpan, TimeProvider.System) { }

    private readonly CancellationToken _deadlineToken = deadline.Token;
    private bool _disposed;

    public override bool CanRead => inner.CanRead;
    public override bool CanSeek => inner.CanSeek;
    public override bool CanWrite => false;
    public override long Length => inner.Length;
    public override long Position
    {
        get => inner.Position;
        set => inner.Position = value;
    }

    public override int Read(byte[] buffer, int offset, int count) =>
        ReadAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();

    public override int Read(Span<byte> buffer)
    {
        var rented = ArrayPool<byte>.Shared.Rent(buffer.Length);
        try
        {
            var read = Read(rented, 0, buffer.Length);
            rented.AsSpan(0, read).CopyTo(buffer);
            return read;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    public override int ReadByte()
    {
        Span<byte> buffer = stackalloc byte[1];
        return Read(buffer) == 0 ? -1 : buffer[0];
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var boundedRead = readTimeout != Timeout.InfiniteTimeSpan;
        using var linked =
            cancellationToken.CanBeCanceled || boundedRead
                ? LinkedDeadlineSource.Create(timeProvider, _deadlineToken, cancellationToken)
                : null;
        if (boundedRead)
            linked!.CancelAfter(readTimeout);
        var token = linked?.Token ?? _deadlineToken;
        token.ThrowIfCancellationRequested();
        return await inner.ReadAsync(buffer, token).ConfigureAwait(false);
    }

    public override void Flush() => inner.Flush();

    public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        try
        {
            if (disposing && !_disposed)
            {
                _disposed = true;
                ExceptionDispatchInfo? failure = null;
                try
                {
                    deadline.Cancel();
                }
                catch (Exception exception)
                {
                    failure = ExceptionDispatchInfo.Capture(exception);
                }
                finally
                {
                    try
                    {
                        inner.Dispose();
                    }
                    catch (Exception exception)
                    {
                        failure ??= ExceptionDispatchInfo.Capture(exception);
                    }
                    finally
                    {
                        deadline.Dispose();
                    }
                }
                failure?.Throw();
            }
        }
        finally
        {
            base.Dispose(disposing);
        }
    }

    public override async ValueTask DisposeAsync()
    {
        try
        {
            if (!_disposed)
            {
                _disposed = true;
                ExceptionDispatchInfo? failure = null;
                try
                {
                    await deadline.CancelAsync().ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    failure = ExceptionDispatchInfo.Capture(exception);
                }
                finally
                {
                    try
                    {
                        await inner.DisposeAsync().ConfigureAwait(false);
                    }
                    catch (Exception exception)
                    {
                        failure ??= ExceptionDispatchInfo.Capture(exception);
                    }
                    finally
                    {
                        deadline.Dispose();
                    }
                }
                failure?.Throw();
            }
        }
        finally
        {
            await base.DisposeAsync().ConfigureAwait(false);
        }
    }
}
