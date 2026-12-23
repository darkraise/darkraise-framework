using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp.Protocol;

// A server's answer in a rented buffer. Whoever gets it disposes it once the bytes are used, and then the buffer and the
// answer's share of a transfer window are free for the next one.
[Experimental("DRREMOTE001")]
internal sealed class SftpReply : IDisposable
{
    private readonly SftpWindow? _window;
    private byte[]? _buffer;
    private int _share;

    public SftpReply(SftpMessageType type, byte[] buffer, int length, SftpWindow? window, int share)
    {
        Type = type;
        Body = buffer.AsMemory(0, length);
        _buffer = buffer;
        _window = window;
        _share = share;
    }

    public SftpMessageType Type { get; }

    // What stands behind the id, and of a DATA the bytes of the file alone. Empty once the reply was disposed.
    public ReadOnlyMemory<byte> Body { get; private set; }

    // Takes a part of the share over to another request, as the one for the rest of a short answer. Disposing gives back what is
    // left of it.
    public void KeepShare(int bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(bytes, _share);
        _share -= bytes;
    }

    // Once, however often it is called: a buffer that went back twice would be handed to two owners.
    public void Dispose()
    {
        byte[]? buffer = Interlocked.Exchange(ref _buffer, null);
        if (buffer is null)
        {
            return;
        }

        Body = default;
        if (buffer.Length > 0)
        {
            RemoteBuffers.Return(buffer, clear: true);
        }

        _window?.Give(_share);
    }
}
