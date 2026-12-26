using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Remote.Ssh.Transport;

// aes256-ctr and aes128-ctr (RFC 4344 section 4) with a MAC of RFC 4253 section 6.4 or RFC 6668, for old servers. The HMAC covers
// the sequence number, which is not sent, and the packet in the clear, and then the whole packet is encrypted, its length too. So
// the first block is decrypted before the length can be read, and the rest before the MAC can be checked. Until that has held,
// nothing depends on the plaintext but the four bytes of the length: any other difference would tell whoever altered the packet
// something about what it holds.
[Experimental("DRREMOTE001")]
internal sealed class CtrEncryptAndMacPacketCipher : PacketCipher
{
    private readonly AesCtr _cipher;

    // Kept for all packets, because the one-shot methods take only data that stands in one piece.
    private readonly IncrementalHash _mac;

    internal CtrEncryptAndMacPacketCipher(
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

    internal override int HeaderSize => AesCtr.BlockSize;

    internal override int BlockSize => AesCtr.BlockSize;

    internal override bool CountsLengthField => true;

    internal override int TagSize { get; }

    internal override uint ReadLength(uint sequenceNumber, Span<byte> header)
    {
        _cipher.Transform(header);
        return BinaryPrimitives.ReadUInt32BigEndian(header);
    }

    // The first block is in the clear since ReadLength. A packet whose MAC does not hold is wiped, because it has been decrypted
    // by then. The keystream has moved on under it, so no later packet opens either.
    internal override bool TryOpen(uint sequenceNumber, Span<byte> packet)
    {
        Span<byte> plain = packet[..^TagSize];
        _cipher.Transform(plain[AesCtr.BlockSize..]);
        Span<byte> expected = stackalloc byte[HMACSHA512.HashSizeInBytes];
        expected = expected[..TagSize];
        Authenticate(sequenceNumber, plain, expected);
        bool isAuthentic = CryptographicOperations.FixedTimeEquals(expected, packet[^TagSize..]);
        CryptographicOperations.ZeroMemory(expected);
        if (!isAuthentic)
        {
            CryptographicOperations.ZeroMemory(plain);
        }

        return isAuthentic;
    }

    internal override void Seal(uint sequenceNumber, Span<byte> packet)
    {
        Span<byte> plain = packet[..^TagSize];
        Authenticate(sequenceNumber, plain, packet[^TagSize..]);
        _cipher.Transform(plain);
    }

    public override void Dispose()
    {
        _cipher.Dispose();
        _mac.Dispose();
    }

    private void Authenticate(uint sequenceNumber, ReadOnlySpan<byte> plain, Span<byte> tag)
    {
        Span<byte> number = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32BigEndian(number, sequenceNumber);
        _mac.AppendData(number);
        _mac.AppendData(plain);
        _mac.GetHashAndReset(tag);
    }
}
