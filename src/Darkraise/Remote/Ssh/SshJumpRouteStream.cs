using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh;

// The tunnel through a jump host whose connection is the route's own. Its reads and writes are the tunnel's own tasks, so what
// ends the connection to the jump host comes out of them unchanged. Disposing it closes the tunnel and then that connection,
// which nobody else knows of. The synchronous members refuse, as those of the tunnel do.
[Experimental("DRREMOTE001")]
internal sealed class SshJumpRouteStream(Stream tunnel, SshConnection jump) : Stream
{
    public override bool CanRead => tunnel.CanRead;

    public override bool CanWrite => tunnel.CanWrite;

    public override bool CanSeek => tunnel.CanSeek;

    public override long Length => tunnel.Length;

    public override long Position
    {
        get => tunnel.Position;
        set => tunnel.Position = value;
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        tunnel.ReadAsync(buffer, cancellationToken);

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ValidateBufferArguments(buffer, offset, count);
        return tunnel.ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
        tunnel.WriteAsync(buffer, cancellationToken);

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ValidateBufferArguments(buffer, offset, count);
        return tunnel.WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    public override void Flush() => tunnel.Flush();

    public override Task FlushAsync(CancellationToken cancellationToken) => tunnel.FlushAsync(cancellationToken);

    public override int Read(byte[] buffer, int offset, int count) => tunnel.Read(buffer, offset, count);

    public override void Write(byte[] buffer, int offset, int count) => tunnel.Write(buffer, offset, count);

    public override long Seek(long offset, SeekOrigin origin) => tunnel.Seek(offset, origin);

    public override void SetLength(long value) => tunnel.SetLength(value);

    // Done when the connection to the jump host has ended too, which every call waits for.
    public override async ValueTask DisposeAsync()
    {
        await tunnel.DisposeAsync().ConfigureAwait(false);
        await jump.DisposeAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
    }

    // Sets the same in motion and waits for nothing.
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            tunnel.Dispose();
            _ = jump.DisposeAsync().AsTask();
        }

        base.Dispose(disposing);
    }
}
