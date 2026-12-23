using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Testing;

// A payload in a buffer with room for the packet around it, so that it is sealed where it stands. The doubles use these again
// and again: an echo allocates nothing.
[Experimental("DRREMOTE001")]
internal sealed class PeerPacket
{
    private byte[] _buffer = new byte[256];

    // Of the payload.
    public int Length { get; private set; }

    // The whole of it, with the payload at PacketSealer.PayloadOffset.
    public Memory<byte> Buffer => _buffer;

    public Span<byte> Payload => _buffer.AsSpan(PacketSealer.PayloadOffset, Length);

    // What a test sends itself is not shown to SshServerPeerOptions.Outgoing.
    public bool IsRaw { get; set; }

    // On our NEWKEYS alone: the cipher of every packet behind it, and whether their numbers start again at 0.
    public PacketCipher? NextCipher { get; set; }

    public bool RestartsSequence { get; set; }

    // Ends when the packet has been written, or fails when it cannot be.
    public TaskCompletionSource? Written { get; set; }

    // Makes the packet one with a payload of this length, which the caller fills in.
    public Span<byte> Reset(int length)
    {
        int needed = checked(length + PacketSealer.MaxOverhead);
        if (_buffer.Length < needed)
        {
            _buffer = new byte[Math.Max(needed, 2 * _buffer.Length)];
        }

        Length = length;
        IsRaw = false;
        NextCipher = null;
        RestartsSequence = false;
        Written = null;
        return Payload;
    }

    public void Set(ReadOnlySpan<byte> payload) => payload.CopyTo(Reset(payload.Length));
}
