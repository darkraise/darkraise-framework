using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Channels;

// One write in its channel's queue, or the EOF that stands behind the writes made before it. Everything here is used under the
// channel's lock but for the members of the base. The caller's memory is read only while the write is in the queue, so once
// WriteAsync has ended, in whatever way, the caller may use the memory again.
[Experimental("DRREMOTE001")]
internal sealed class SshChannelWrite : SshChannelWait
{
    private readonly SshChannel _channel;

    public SshChannelWrite(SshChannel channel)
    {
        _channel = channel;
        Node = new LinkedListNode<SshChannelWrite>(this);
    }

    // Its place in the queue, made once, so that queueing allocates nothing.
    public LinkedListNode<SshChannelWrite> Node { get; }

    public bool IsQueued => Node.List is not null;

    public bool IsEof { get; private set; }

    // What is not in a packet yet.
    public ReadOnlyMemory<byte> Rest { get; private set; }

    public void Begin(ReadOnlyMemory<byte> data, bool isEof)
    {
        Rest = data;
        IsEof = isEof;
    }

    // Moves the next bytes into a packet.
    public void CopyTo(Span<byte> destination)
    {
        Rest.Span[..destination.Length].CopyTo(destination);
        Rest = Rest[destination.Length..];
    }

    // It has left the queue, and lets go of the caller's memory.
    public void Release() => Rest = default;

    protected override void OnCancelled(CancellationToken cancellationToken) => _channel.Cancel(this, cancellationToken);

    protected override void OnTaken() => _channel.Reuse(this);
}
