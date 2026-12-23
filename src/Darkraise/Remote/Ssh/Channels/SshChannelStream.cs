using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Channels;

// A channel, or one side of it, as a Stream. Its reads and writes are the channel's own tasks, so waiting allocates nothing
// here either. Nothing is held back, so there is nothing to flush. The synchronous members refuse: a thread of the pool that
// waited here could be the one that the loops of the connection need.
//
// What disposing it does depends on the kind: see SshStreamKind. Dispose only sets that in motion. DisposeAsync of an input
// also waits until the EOF is in a packet. Neither throws: a channel that has ended has nobody left to tell.
[Experimental("DRREMOTE001")]
internal sealed class SshChannelStream(SshChannel channel, SshStreamKind kind) : Stream
{
    private int _disposed;

    public override bool CanRead => !IsDisposed && Reads;

    public override bool CanWrite => !IsDisposed && Writes;

    public override bool CanSeek => false;

    public override long Length => throw NotSeekable();

    public override long Position
    {
        get => throw NotSeekable();
        set => throw NotSeekable();
    }

    private bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    private bool Reads => kind == SshStreamKind.Error || (kind != SshStreamKind.Input && !channel.HasSink);

    private bool Writes => kind is SshStreamKind.Input or SshStreamKind.Tunnel;

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (!Reads)
        {
            throw new NotSupportedException("This stream cannot be read.");
        }

        return kind == SshStreamKind.Error
            ? channel.ReadErrorAsync(buffer, cancellationToken)
            : channel.ReadAsync(buffer, cancellationToken);
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ValidateBufferArguments(buffer, offset, count);
        return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (!Writes)
        {
            throw new NotSupportedException("This stream cannot be written to.");
        }

        return channel.WriteAsync(buffer, cancellationToken);
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ValidateBufferArguments(buffer, offset, count);
        return WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    public override void Flush() { }

    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public override int Read(byte[] buffer, int offset, int count) => throw NotSynchronous(nameof(ReadAsync));

    public override void Write(byte[] buffer, int offset, int count) => throw NotSynchronous(nameof(WriteAsync));

    public override long Seek(long offset, SeekOrigin origin) => throw NotSeekable();

    public override void SetLength(long value) => throw NotSeekable();

    public override async ValueTask DisposeAsync()
    {
        if (kind == SshStreamKind.Input && TryDispose())
        {
            try
            {
                await channel.SendEofAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception e) when (e is RemoteException or ObjectDisposedException)
            {
                // The channel or its connection ended first, which ends the input as well.
            }
        }

        await base.DisposeAsync().ConfigureAwait(false);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && TryDispose())
        {
            switch (kind)
            {
                case SshStreamKind.Input:
                    channel.SendEof();
                    break;
                case SshStreamKind.Tunnel:
                    channel.Close();
                    break;
                default:
                    channel.StopReading(errors: kind == SshStreamKind.Error);
                    break;
            }
        }

        base.Dispose(disposing);
    }

    // True for the first call alone.
    private bool TryDispose() => Interlocked.Exchange(ref _disposed, 1) == 0;

    private static NotSupportedException NotSeekable() => new("This stream has no position and no length.");

    private static NotSupportedException NotSynchronous(string instead) =>
        new($"This stream has no synchronous reads and writes. Use {instead}.");
}
