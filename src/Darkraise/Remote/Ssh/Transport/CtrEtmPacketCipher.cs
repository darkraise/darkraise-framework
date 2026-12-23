using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Remote.Ssh.Transport;

// aes256-ctr and aes128-ctr (RFC 4344 section 4) with one of OpenSSH's encrypt-then-MAC codes. The length field stays in the
// clear. The HMAC covers the sequence number, which is not sent, the length field and the ciphertext, so an altered packet is
// refused before any of it is decrypted.
[Experimental("DRREMOTE001")]
internal sealed class CtrEtmPacketCipher : PacketCipher
{
    private readonly AesCtr _cipher;

    // Kept for all packets, because the one-shot methods take only data that stands in one piece.
    private readonly IncrementalHash _mac;

    internal CtrEtmPacketCipher(
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> counter,
        HashAlgorithmName hash,
        ReadOnlySpan<byte> macKey
    )
    {
        _cipher = new AesCtr(key, counter);
        _mac = IncrementalHash.CreateHMAC(hash, macKey);
        TagSize = _mac.HashLengthInBytes;
    }

    internal override int HeaderSize => LengthFieldSize;

    internal override int BlockSize => AesCtr.BlockSize;

    internal override bool CountsLengthField => false;

    internal override int TagSize { get; }

    internal override uint ReadLength(uint sequenceNumber, Span<byte> header) => BinaryPrimitives.ReadUInt32BigEndian(header);

    internal override bool TryOpen(uint sequenceNumber, Span<byte> packet)
    {
        Span<byte> expected = stackalloc byte[HMACSHA512.HashSizeInBytes];
        expected = expected[..TagSize];
        Authenticate(sequenceNumber, packet[..^TagSize], expected);
        bool authentic = CryptographicOperations.FixedTimeEquals(expected, packet[^TagSize..]);
        CryptographicOperations.ZeroMemory(expected);
        if (authentic)
        {
            _cipher.Transform(packet[LengthFieldSize..^TagSize]);
        }

        return authentic;
    }

    internal override void Seal(uint sequenceNumber, Span<byte> packet)
    {
        _cipher.Transform(packet[LengthFieldSize..^TagSize]);
        Authenticate(sequenceNumber, packet[..^TagSize], packet[^TagSize..]);
    }

    public override void Dispose()
    {
        _cipher.Dispose();
        _mac.Dispose();
    }

    private void Authenticate(uint sequenceNumber, ReadOnlySpan<byte> packet, Span<byte> tag)
    {
        Span<byte> number = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32BigEndian(number, sequenceNumber);
        _mac.AppendData(number);
        _mac.AppendData(packet);
        _mac.GetHashAndReset(tag);
    }
}
