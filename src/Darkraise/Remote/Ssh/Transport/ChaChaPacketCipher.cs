using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Remote.Ssh.Transport;

// chacha20-poly1305@openssh.com. The length field is encrypted under a key of its own, so it can be read before the packet is
// whole. Every packet stands by itself, with its sequence number as the nonce, which is why the cipher is safe only under strict
// key exchange (CVE-2023-48795): nothing here notices a packet that was cut out while another one was slipped in.
[Experimental("DRREMOTE001")]
internal sealed class ChaChaPacketCipher(ReadOnlySpan<byte> key) : PacketCipher
{
    private readonly OpenSshChaChaPoly _cipher = new(key);

    internal override int HeaderSize => LengthFieldSize;

    internal override int BlockSize => 8;

    internal override bool CountsLengthField => false;

    internal override int TagSize => OpenSshChaChaPoly.TagSize;

    // Leaves the header as it is, because the tag covers the encrypted length.
    internal override uint ReadLength(uint sequenceNumber, Span<byte> header) => _cipher.DecryptLength(sequenceNumber, header);

    internal override bool TryOpen(uint sequenceNumber, Span<byte> packet) =>
        _cipher.TryOpen(sequenceNumber, packet[..^OpenSshChaChaPoly.TagSize], packet[^OpenSshChaChaPoly.TagSize..]);

    internal override void Seal(uint sequenceNumber, Span<byte> packet) =>
        _cipher.Seal(sequenceNumber, packet[..^OpenSshChaChaPoly.TagSize], packet[^OpenSshChaChaPoly.TagSize..]);

    public override void Dispose() => _cipher.Dispose();
}
