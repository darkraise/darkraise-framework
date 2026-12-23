using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Transport;

// The packets before the first NEWKEYS, in the clear and without a tag. The signature at the end of the key exchange proves the
// KEXINITs and the exchanged keys; whatever else came this way stays unproven.
[Experimental("DRREMOTE001")]
internal sealed class ClearPacketCipher : PacketCipher
{
    internal override int HeaderSize => LengthFieldSize;

    internal override int BlockSize => 8;

    internal override bool CountsLengthField => true;

    internal override int TagSize => 0;

    internal override uint ReadLength(uint sequenceNumber, Span<byte> header) => BinaryPrimitives.ReadUInt32BigEndian(header);

    internal override bool TryOpen(uint sequenceNumber, Span<byte> packet) => true;

    internal override void Seal(uint sequenceNumber, Span<byte> packet) { }

    public override void Dispose() { }
}
