using System.Buffers;

namespace Darkraise.Remote.Testing;

// A message of the server's own: the first bytes of a buffer, which may be one of the pool's.
internal readonly record struct SftpPeerReply(byte[] Buffer, int Length, bool IsRented)
{
    public SftpPeerReply(byte[] message)
        : this(message, message.Length, IsRented: false) { }

    public ReadOnlyMemory<byte> Message => Buffer.AsMemory(0, Length);

    public void Release()
    {
        if (IsRented)
        {
            ArrayPool<byte>.Shared.Return(Buffer);
        }
    }
}
